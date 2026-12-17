"""Builds the macOS and Linux RomRedux and packs them, from Windows.

    python tools/package_cross.py OUT_FOLDER

Writes into OUT_FOLDER:
    RomRedux-macOS-AppleSilicon.tar.gz   RomRedux.app for M1 and later
    RomRedux-macOS-Intel.tar.gz          RomRedux.app for Intel Macs
    RomRedux-Linux-x64.tar.gz            folder with RomRedux, a .desktop file and the icon
    RomRedux-Linux-arm64.tar.gz
A zip made on Windows forgets which files may run; tar keeps it, so every package is a tar.gz
(Finder opens it with a double click, as does any Linux file manager).
"""
import io
import os
import shutil
import struct
import subprocess
import sys
import tarfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PROJECT = os.path.join(ROOT, "cross", "RomRedux.Cross.csproj")
PNG = os.path.join(ROOT, "cross", "RomRedux.png")

TARGETS = [
    ("osx-arm64", "RomRedux-macOS-AppleSilicon"),
    ("osx-x64", "RomRedux-macOS-Intel"),
    ("linux-x64", "RomRedux-Linux-x64"),
    ("linux-arm64", "RomRedux-Linux-arm64"),
]


def version():
    with open(PROJECT, encoding="utf-8") as f:
        text = f.read()
    return text.split("<Version>")[1].split("</Version>")[0]


def publish(rid, out):
    shutil.rmtree(out, ignore_errors=True)
    subprocess.run(
        ["dotnet", "publish", PROJECT, "-c", "Release", "-r", rid, "-o", out, "--nologo", "-v", "q"],
        check=True,
    )


# ---------------------------------------------------------------- Mach-O facts


def macho_facts(path):
    """The lowest macOS a Mach-O file asks for, and whether it carries a signature."""
    with open(path, "rb") as f:
        data = f.read(64 * 1024)
    magic = struct.unpack_from("<I", data, 0)[0]
    if magic != 0xFEEDFACF:
        return None, False
    ncmds = struct.unpack_from("<I", data, 16)[0]
    at, minos, signed = 32, None, False
    for _ in range(ncmds):
        cmd, size = struct.unpack_from("<II", data, at)
        if cmd == 0x32:  # LC_BUILD_VERSION
            v = struct.unpack_from("<I", data, at + 12)[0]
            minos = f"{v >> 16}.{(v >> 8) & 0xFF}"
        elif cmd == 0x24:  # LC_VERSION_MIN_MACOSX
            v = struct.unpack_from("<I", data, at + 8)[0]
            minos = f"{v >> 16}.{(v >> 8) & 0xFF}"
        elif cmd == 0x1D:  # LC_CODE_SIGNATURE
            signed = True
        at += size
    return minos, signed


def lowest_macos(folder):
    """The newest of the minimum versions the bundle's own binaries ask for: what the app needs."""
    found = []
    for name in os.listdir(folder):
        path = os.path.join(folder, name)
        if os.path.isfile(path) and (name == "RomRedux" or name.endswith(".dylib")):
            minos, _ = macho_facts(path)
            if minos:
                found.append(tuple(int(x) for x in minos.split(".")))
    best = max(found) if found else (12, 0)
    return f"{best[0]}.{best[1]}"


# ---------------------------------------------------------------- icon


def icns():
    """An .icns built from the PNG: the same pixel cube at 128, 256 and 512, enlarged without smoothing."""
    entries = b""
    for kind, size in ((b"ic07", 128), (b"ic08", 256), (b"ic09", 512)):
        png = scaled_png(size)
        entries += kind + struct.pack(">I", len(png) + 8) + png
    return b"icns" + struct.pack(">I", len(entries) + 8) + entries


def scaled_png(size):
    script = (
        "Add-Type -AssemblyName System.Drawing;"
        f"$s=[System.Drawing.Image]::FromFile('{PNG}');"
        f"$b=New-Object System.Drawing.Bitmap {size},{size};"
        "$g=[System.Drawing.Graphics]::FromImage($b);"
        "$g.InterpolationMode='NearestNeighbor';$g.PixelOffsetMode='Half';"
        f"$g.DrawImage($s,0,0,{size},{size});"
        "$m=New-Object System.IO.MemoryStream;$b.Save($m,[System.Drawing.Imaging.ImageFormat]::Png);"
        "[Console]::Out.Write([Convert]::ToBase64String($m.ToArray()))"
    )
    out = subprocess.run(["pwsh", "-NoProfile", "-Command", script], check=True, capture_output=True, text=True).stdout
    import base64

    return base64.b64decode(out)


# ---------------------------------------------------------------- packing


def add_bytes(tar, name, data, mode=0o644):
    info = tarfile.TarInfo(name)
    info.size = len(data)
    info.mode = mode
    info.mtime = 0
    tar.addfile(info, io.BytesIO(data))


def add_tree(tar, folder, prefix, executables):
    for base, dirs, files in os.walk(folder):
        dirs.sort()
        for name in sorted(files):
            path = os.path.join(base, name)
            rel = os.path.relpath(path, folder).replace("\\", "/")
            with open(path, "rb") as f:
                data = f.read()
            mode = 0o755 if rel in executables or name.endswith((".dylib", ".so")) else 0o644
            add_bytes(tar, f"{prefix}/{rel}", data, mode)


def info_plist(ver, minos):
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>RomRedux</string>
    <key>CFBundleDisplayName</key><string>RomRedux</string>
    <key>CFBundleIdentifier</key><string>app.romredux.RomRedux</string>
    <key>CFBundleExecutable</key><string>RomRedux</string>
    <key>CFBundleIconFile</key><string>RomRedux</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>{ver}</string>
    <key>CFBundleVersion</key><string>{ver}</string>
    <key>CFBundleDevelopmentRegion</key><string>tr</string>
    <key>LSMinimumSystemVersion</key><string>{minos}</string>
    <key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSHumanReadableCopyright</key><string>RomRedux</string>
</dict>
</plist>
""".encode("utf-8")


MAC_README = """RomRedux {ver} · macOS ({chip})

1. Bu klasördeki RomRedux.app'i Uygulamalar klasörüne sürükle.
2. Uygulama Apple'a kayıtlı bir geliştirici imzası taşımadığı için macOS ilk açılışta "hasarlı" ya da
   "doğrulanamadı" diyebilir.
   Terminal'i aç ve şu iki satırı çalıştır:

       xattr -dr com.apple.quarantine /Applications/RomRedux.app
       codesign --force --deep -s - /Applications/RomRedux.app

   Sonra RomRedux'u normal açabilirsin.
3. Önce denemeyi çalıştır; yalnızca kendi yazdığı dosyalara dokunur (ana klasörde romredux-selftest):

       /Applications/RomRedux.app/Contents/MacOS/RomRedux --selftest

   Sonunda "SONUÇ: hepsi tuttu." yazmalı. Yazmazsa gerçek klasörlerde kullanma, çıktıyı sakla.
4. Uygulamalar klasöründeki programlar için: Sistem Ayarları > Gizlilik ve Güvenlik >
   Uygulama Yönetimi ve Tam Disk Erişimi'nde RomRedux'a izin ver.

Yalnızca APFS disklerde çalışır. iCloud'daki, kilitli, klonlanmış ve 2 GB'tan büyük dosyalara dokunmaz.
Microsoft'un .NET 10 için desteklediği sürümler macOS 15, 26 ve 27; dosyalar en az macOS {minos} ister,
12–14'te açılabilir ama orada denenmedi.
"""

MAC_README_EN = """RomRedux {ver} · macOS ({chip})

1. Drag RomRedux.app from this folder into your Applications folder.
2. RomRedux has no Apple developer signature, so on first launch macOS may say the app "is damaged and
   can't be opened" or "cannot be verified". The app is not damaged.
   Open Terminal and run these two lines:

       xattr -dr com.apple.quarantine /Applications/RomRedux.app
       codesign --force --deep -s - /Applications/RomRedux.app

   The first removes the "downloaded from the internet" mark; the second signs the app locally on this Mac.
   RomRedux then opens normally. Later updates come from inside the app; these steps are needed only once.
3. Run the self-test first; it touches only files it writes itself (romredux-selftest in your home folder):

       /Applications/RomRedux.app/Contents/MacOS/RomRedux --selftest

   It must end with "SONUÇ: hepsi tuttu." (Turkish for "all checks held"). If it does not, do not use it on
   real folders, and keep the output.
4. For programs in the Applications folder: in System Settings > Privacy & Security, allow RomRedux under
   App Management and Full Disk Access.

Works only on APFS disks. Skips files in iCloud, locked and cloned files, and files over 2 GB.
Microsoft supports .NET 10 on macOS 15, 26 and 27; the files need at least macOS {minos} and may open on
12–14, but were not tried there.
"""

LINUX_README_EN = """RomRedux {ver} · Linux ({chip})

Works only on Btrfs disks (Fedora, openSUSE, and distributions installed with Btrfs). ext4 and xfs have no
file compression; RomRedux does not accept folders on them.

To run:

    tar xzf RomRedux-Linux-{chip}.tar.gz
    cd RomRedux
    ./RomRedux

Run the self-test first; it touches only files it writes itself (romredux-selftest in your home folder):

    ./RomRedux --selftest

It must end with "SONUÇ: hepsi tuttu." (Turkish for "all checks held"). If it does not, do not use it on
real folders, and keep the output.

To add it to the menu: replace the two paths in romredux.desktop with this folder's location and copy the
file into ~/.local/share/applications/.

For system folders such as /usr and /opt: sudo -E ./RomRedux
"""

LINUX_README = """RomRedux {ver} · Linux ({chip})

Yalnızca Btrfs disklerde çalışır (Fedora, openSUSE ve kurulumda Btrfs seçilmiş dağıtımlar). ext4 ve xfs dosya
sıkıştırmasını bilmez; RomRedux o disklerdeki klasörleri kabul etmez.

Çalıştırmak için:

    tar xzf RomRedux-Linux-{chip}.tar.gz
    cd RomRedux
    ./RomRedux

Önce denemeyi çalıştır; yalnızca kendi yazdığı dosyalara dokunur (ana klasörde romredux-selftest):

    ./RomRedux --selftest

Sonunda "SONUÇ: hepsi tuttu." yazmalı. Yazmazsa gerçek klasörlerde kullanma, çıktıyı sakla.

Menüye eklemek için romredux.desktop içindeki iki yolu bu klasörün yeriyle değiştir ve dosyayı
~/.local/share/applications/ içine kopyala.

/usr ve /opt gibi sisteme ait klasörler için: sudo -E ./RomRedux
Anlık görüntüsü (snapshot) alınmış ya da başka dosyayla blok paylaşan dosyalar atlanır: onları
sıkıştırmak diski doldururdu.
"""

DESKTOP = """[Desktop Entry]
Type=Application
Name=RomRedux
Comment=Btrfs disk sıkıştırma
Exec=/opt/RomRedux/RomRedux
Icon=/opt/RomRedux/RomRedux.png
Terminal=false
Categories=System;Utility;
"""


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    out = os.path.abspath(sys.argv[1])
    os.makedirs(out, exist_ok=True)
    ver = version()
    icon = icns()
    with open(PNG, "rb") as f:
        png = f.read()

    for rid, name in TARGETS:
        print(f"== {rid}")
        folder = os.path.join(out, "publish-" + rid)
        publish(rid, folder)
        chip = {"osx-arm64": "Apple Silicon", "osx-x64": "Intel", "linux-x64": "x64", "linux-arm64": "arm64"}[rid]
        archive = os.path.join(out, name + ".tar.gz")
        with tarfile.open(archive, "w:gz", format=tarfile.PAX_FORMAT) as tar:
            if rid.startswith("osx"):
                minos = lowest_macos(folder)
                _, signed = macho_facts(os.path.join(folder, "RomRedux"))
                print(f"   macOS {minos}+ · apphost {'imzalı (ad-hoc)' if signed else 'İMZASIZ'}")
                app = "RomRedux.app/Contents"
                add_tree(tar, folder, app + "/MacOS", {"RomRedux", "createdump"})
                add_bytes(tar, app + "/Info.plist", info_plist(ver, minos))
                add_bytes(tar, app + "/PkgInfo", b"APPL????")
                add_bytes(tar, app + "/Resources/RomRedux.icns", icon)
                add_bytes(tar, "OKU-BENI.txt", MAC_README.format(ver=ver, chip=chip, minos=minos).encode("utf-8"))
                add_bytes(tar, "README.txt", MAC_README_EN.format(ver=ver, chip=chip, minos=minos).encode("utf-8"))
            else:
                add_tree(tar, folder, "RomRedux", {"RomRedux", "createdump"})
                add_bytes(tar, "RomRedux/RomRedux.png", png)
                add_bytes(tar, "RomRedux/romredux.desktop", DESKTOP.encode("utf-8"))
                add_bytes(tar, "RomRedux/OKU-BENI.txt", LINUX_README.format(ver=ver, chip=rid.split("-")[1]).encode("utf-8"))
                add_bytes(tar, "RomRedux/README.txt", LINUX_README_EN.format(ver=ver, chip=rid.split("-")[1]).encode("utf-8"))
        shutil.rmtree(folder)
        print(f"   {os.path.basename(archive)} · {os.path.getsize(archive) / 1e6:.1f} MB")
    return 0


if __name__ == "__main__":
    sys.exit(main())
