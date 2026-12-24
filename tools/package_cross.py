"""Builds the macOS and Linux RomRedux and packs them, from Windows.

    python tools/package_cross.py OUT_FOLDER

Writes into OUT_FOLDER:
    RomRedux-macOS-AppleSilicon-App.tar.gz   RomRedux.app for M1 and later
    RomRedux-macOS-Intel-App.tar.gz          RomRedux.app for Intel Macs
    RomRedux-Linux-x64.tar.gz            folder with RomRedux, a .desktop file and the icon
    RomRedux-Linux-arm64.tar.gz
A zip made on Windows forgets which files may run; tar keeps it, so every package is a tar.gz
(Finder opens it with a double click, as does any Linux file manager).
"""
import gzip
import io
import hashlib
import json
import os
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
from pathlib import Path

import mac_bundle
from mac_check import check_archive

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PROJECT = os.path.join(ROOT, "cross", "RomRedux.Cross.csproj")
PNG = os.path.join(ROOT, "cross", "RomRedux.png")
REMOVER = os.path.join(ROOT, "cross", "uninstall.sh")

TARGETS = [
    ("osx-arm64", "RomRedux-macOS-AppleSilicon-App"),
    ("osx-x64", "RomRedux-macOS-Intel-App"),
    ("linux-x64", "RomRedux-Linux-x64"),
    ("linux-arm64", "RomRedux-Linux-arm64"),
]


def version():
    with open(PROJECT, encoding="utf-8") as f:
        text = f.read()
    return text.split("<Version>")[1].split("</Version>")[0]


def publish(rid, out):
    os.mkdir(out)
    args = ["dotnet", "publish", PROJECT, "-c", "Release", "-r", rid, "-o", out, "--nologo", "-v", "q"]
    if rid.startswith("osx-"):
        # The managed files stay inside the executable. No runtime extraction directory.
        args.extend(["-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=false",
                     "-p:EnableCompressionInSingleFile=false"])
    subprocess.run(args, check=True)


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
        "$s=[System.Drawing.Image]::FromFile($env:ROMREDUX_PACK_ICON);"
        f"$b=New-Object System.Drawing.Bitmap {size},{size};"
        "$g=[System.Drawing.Graphics]::FromImage($b);"
        "$g.InterpolationMode='NearestNeighbor';$g.PixelOffsetMode='Half';"
        f"$g.DrawImage($s,0,0,{size},{size});"
        "$m=New-Object System.IO.MemoryStream;$b.Save($m,[System.Drawing.Imaging.ImageFormat]::Png);"
        "[Console]::Out.Write([Convert]::ToBase64String($m.ToArray()))"
    )
    out = subprocess.run(["pwsh", "-NoProfile", "-Command", script], check=True,
                         env=dict(os.environ, ROMREDUX_PACK_ICON=PNG), capture_output=True, text=True).stdout
    import base64

    return base64.b64decode(out)


# ---------------------------------------------------------------- packing


def add_bytes(tar, name, data, mode=0o644):
    info = tarfile.TarInfo(name)
    info.size = len(data)
    info.mode = mode
    info.mtime = 0
    tar.addfile(info, io.BytesIO(data))
    if name.startswith(tar.bundle_prefix):
        tar.payload[name[len(tar.bundle_prefix):]] = hashlib.sha256(data).hexdigest()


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

1. 0.6.1'den geçişte Güncellemeye bak üzerinden resmî GitHub sayfasını aç. İşlem
   bitince RomRedux'u kapat. Finder'da eski RomRedux.app'i ayrı bir klasöre taşı.
   Yeni RomRedux.app'i Uygulamalar'a tek parça olarak sürükle. Paketlerin içeriğini
   birleştirme. Eski kopyayı yeni uygulamayı doğrulayana kadar sakla. Ayarları ve
   geçmişi içeren ~/Library/Application Support/RomRedux klasörüne dokunma.
   Bu geçiş bir defalık. 0.6.2'den itibaren sonraki sürümleri uygulama içinden alabilirsin.
2. Ücretsiz ad hoc imza paket bütünlüğü içindir. Apple Developer ID ve noter onayı yok.
   macOS ilk açılışta geliştiriciyi doğrulayamayabilir veya açılışı engelleyebilir.
   Paketi yalnızca resmî GitHub sayfasından indir ve SHA256SUMS.txt ile karşılaştır.
   macOS dosyanın hasarlı veya zararlı olduğunu bildirirse açma. Apple'ın açıklaması
   https://support.apple.com/tr-tr/102445
   Sürümler https://github.com/hero-999-dev/RomRedux/releases/latest sayfasında.
   Güncellemeye bak düğmesi aynı depodaki yeni sürümleri denetler.
3. Önce denemeyi çalıştır; yalnızca kendi yazdığı dosyalara dokunur (ana klasörde romredux-selftest):

       /Applications/RomRedux.app/Contents/MacOS/RomRedux --selftest

   Sonunda "SONUÇ: hepsi tuttu." yazmalı. Yazmazsa gerçek klasörlerde kullanma, çıktıyı sakla.
4. Uygulamalar klasöründeki programlar için: Sistem Ayarları > Gizlilik ve Güvenlik >
   Uygulama Yönetimi ve Tam Disk Erişimi'nde RomRedux'a izin ver.
5. Kaldırmak için Ayarlar sekmesindeki RomRedux'u kaldır düğmesini kullan. Uygulamayı yalnızca Çöp
   Sepeti'ne taşımak ayarları, geçmişi ve otomatik tekrarı silmez.

Yalnızca APFS disklerde çalışır. iCloud'daki, kilitli, klonlanmış ve 2 GB'tan büyük dosyalara dokunmaz.
Paketin teknik alt sınırı macOS {minos}. .NET 10 için desteklenen sürümleri Microsoft'tan kontrol et.
https://learn.microsoft.com/tr-tr/dotnet/core/install/macos
"""

MAC_README_EN = """RomRedux {ver} · macOS ({chip})

1. If upgrading from 0.6.1, open the official GitHub release from Check for updates.
   Wait for any work to finish, quit RomRedux and move the old RomRedux.app to a
   separate folder in Finder. Drag the new RomRedux.app into Applications as a
   complete app. Do not merge the bundles. Keep the old copy until the new one works.
   Leave ~/Library/Application Support/RomRedux in place for settings and history.
   This is a one-time step. From 0.6.2 onward, use the app for subsequent GitHub updates.
2. The ad hoc signature checks package integrity. It provides no Developer ID or notarization.
   macOS may warn about the developer or block the first launch.
   Download only from the official GitHub release and check the archive against SHA256SUMS.txt.
   If macOS reports damage or malware, do not open it. See Apple's guidance at
   https://support.apple.com/en-us/102445
   Open https://github.com/hero-999-dev/RomRedux/releases/latest
   or use Check for updates to check the same repository from the app.
3. Run the self-test first; it touches only files it writes itself (romredux-selftest in your home folder):

       /Applications/RomRedux.app/Contents/MacOS/RomRedux --selftest

   It must end with "SONUÇ: hepsi tuttu." (Turkish for "all checks held"). If it does not, do not use it on
   real folders, and keep the output.
4. For programs in the Applications folder: in System Settings > Privacy & Security, allow RomRedux under
   App Management and Full Disk Access.
5. To remove it, use Remove RomRedux on the Settings tab. Moving the app to the Trash alone leaves the
   settings, history and automatic repeat behind.

Works only on APFS disks. Skips files in iCloud, locked and cloned files, and files over 2 GB.
The binary minimum is macOS {minos}. Check Microsoft's current list of versions supported by .NET 10.
https://learn.microsoft.com/en-us/dotnet/core/install/macos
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

To add it to the menu, copy romredux.desktop to ~/.local/share/applications/ first.
Change the two paths in that copy only. Keep personal files outside the installation folder.

Check for updates looks for a newer version in the official GitHub repository. The releases are at
https://github.com/hero-999-dev/RomRedux/releases/latest
For a manual download, compare the archive with SHA256SUMS.txt on the release page.

For system folders such as /usr and /opt: sudo -E ./RomRedux

To remove RomRedux with its settings, history, automatic repeat and menu entry, run this without sudo:

    ./uninstall.sh

It asks first. Your compressed files stay compressed and open without RomRedux too.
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

Menüye eklemek için önce romredux.desktop dosyasını ~/.local/share/applications/ içine kopyala.
Yalnızca bu kopyadaki iki yolu değiştir. Kişisel dosyalarını uygulama klasörünün dışında tut.

Güncellemeye bak düğmesi resmî GitHub deposunu denetler. Sürümler:
https://github.com/hero-999-dev/RomRedux/releases/latest
Paketi elle indirirsen arşivi sürüm sayfasındaki SHA256SUMS.txt ile karşılaştır.

/usr ve /opt gibi sisteme ait klasörler için: sudo -E ./RomRedux
Anlık görüntüsü (snapshot) alınmış ya da başka dosyayla blok paylaşan dosyalar atlanır: onları
sıkıştırmak diski doldururdu.

RomRedux'u ayarları, geçmişi, otomatik tekrarı ve menü girdisiyle kaldırmak için bunu sudo olmadan çalıştır:

    ./uninstall.sh

Önce sorar. Sıkıştırılmış dosyaların öyle kalır ve RomRedux olmadan da açılır.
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


def build(out, targets=TARGETS):
    if any(rid.startswith("osx") for rid, _ in targets):
        mac_bundle.signer()
    os.makedirs(out, exist_ok=True)
    ver = version()
    icon = icns()
    with open(PNG, "rb") as f:
        png = f.read()

    for rid, name in targets:
        print(f"== {rid}")
        folder = os.path.join(os.path.abspath(out), "publish-" + rid)
        publish(rid, folder)
        published = Path(folder).stat()
        chip = {"osx-arm64": "Apple Silicon", "osx-x64": "Intel", "linux-x64": "x64", "linux-arm64": "arm64"}[rid]
        archive = os.path.join(out, name + ".tar.gz")
        # Omit the build time and local filename from the gzip header.
        with (open(archive, "xb") as target,
              gzip.GzipFile(filename="", mode="wb", fileobj=target, mtime=0, compresslevel=9) as gzip_file,
              tarfile.open(fileobj=gzip_file, mode="w", format=tarfile.PAX_FORMAT) as tar):
            tar.bundle_prefix = "RomRedux.app/" if rid.startswith("osx") else "RomRedux/"
            tar.payload = {}
            if rid.startswith("osx"):
                minos = lowest_macos(folder)
                with tempfile.TemporaryDirectory(prefix="romredux-mac-") as work:
                    app = Path(work) / "RomRedux.app"
                    checked = mac_bundle.build(Path(folder), app, rid, info_plist(ver, minos), icon)
                    add_tree(tar, app, "RomRedux.app", {"Contents/MacOS/RomRedux"})
                add_bytes(tar, "OKU-BENI.txt", MAC_README.format(ver=ver, chip=chip, minos=minos).encode("utf-8"))
                add_bytes(tar, "README.txt", MAC_README_EN.format(ver=ver, chip=chip, minos=minos).encode("utf-8"))
            else:
                add_tree(tar, folder, "RomRedux", {"RomRedux", "createdump"})
                add_bytes(tar, "RomRedux/RomRedux.png", png)
                add_bytes(tar, "RomRedux/romredux.desktop", DESKTOP.encode("utf-8"))
                with open(REMOVER, "rb") as f:
                    add_bytes(tar, "RomRedux/uninstall.sh", f.read().replace(b"\r\n", b"\n"), 0o755)
                add_bytes(tar, "RomRedux/OKU-BENI.txt", LINUX_README.format(ver=ver, chip=rid.split("-")[1]).encode("utf-8"))
                add_bytes(tar, "RomRedux/README.txt", LINUX_README_EN.format(ver=ver, chip=rid.split("-")[1]).encode("utf-8"))
                inventory = json.dumps({"Version": ver, "Rid": rid, "Files": tar.payload}, sort_keys=True).encode("utf-8")
                add_bytes(tar, "RomRedux/RomRedux.files.json", inventory)
        if rid.startswith("osx"):
            if check_archive(archive, rid, ver) != checked:
                raise ValueError(f"{name}: packed bundle differs from its verified input")
            print(f"   macOS {minos}+ · ad hoc · {checked['signedSlices']} slices · {checked['sealedEntries']} sealed entries")
        output = Path(out).absolute()
        if (Path(folder).resolve(strict=True) != output / ("publish-" + rid)
                or not os.path.samestat(published, Path(folder).lstat())):
            raise RuntimeError("The publish directory changed. Preserving it for inspection.")
        shutil.rmtree(folder)
        print(f"   {os.path.basename(archive)} · {os.path.getsize(archive) / 1e6:.1f} MB")
    return 0


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    return build(os.path.abspath(sys.argv[1]))


if __name__ == "__main__":
    sys.exit(main())
