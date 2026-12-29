"""Build the Windows setup and the five offline release archives, without a Git tag, network upload or release.

Run on Windows from a clean checkout: python tools/package_release.py <new output folder>
"""
from pathlib import Path
import argparse
import hashlib
import os
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

import package_cross

ROOT = Path(__file__).resolve().parents[1]
WIN = ROOT / "src/RomRedux.csproj"


def makensis():
    """NSIS 3 (nsis.sourceforge.io): ROMREDUX_MAKENSIS, the PATH or its usual folder."""
    usual = Path(os.environ.get("ProgramFiles(x86)", "")) / "NSIS/makensis.exe"
    found = os.environ.get("ROMREDUX_MAKENSIS") or shutil.which("makensis") or (usual if usual.is_file() else None)
    if not found or not Path(found).is_file():
        raise RuntimeError("NSIS 3 is needed for the Windows setup: set ROMREDUX_MAKENSIS to makensis.exe.")
    return str(found)


def setup(exe, dest, version):
    path = dest / "RomRedux-Setup.exe"
    subprocess.run([makensis(), "/V2", "/WX", "/INPUTCHARSET", "UTF8", f"/DVERSION={version}", f"/DEXE={exe}",
                    f"/DREMOVER={ROOT / 'src/uninstall.cmd'}", f"/DSIZE={exe.stat().st_size // 1024}",
                    f"/DOUT={path}", str(ROOT / "setup/RomRedux.nsi")], check=True)
    print(f"   {path.name} · {path.stat().st_size / 1e6:.1f} MB")


def windows(dest, version):
    with tempfile.TemporaryDirectory(prefix="romredux-build-") as work:
        subprocess.run(["dotnet", "publish", str(WIN), "-c", "Release", "-r", "win-x64",
                        "--self-contained", "true", "-p:PublishSingleFile=true",
                        "-p:IncludeNativeLibrariesForSelfExtract=true", "--nologo", "-v", "q",
                        "-o", work], check=True)
        path = dest / "RomRedux-Windows.zip"
        entry, remover = "RomRedux/RomRedux.exe", "RomRedux/Uninstall RomRedux.cmd"
        # The same bytes the program carries for copies that came without the file.
        text = (ROOT / "src/uninstall.cmd").read_bytes()
        if b"\n" in text.replace(b"\r\n", b""):
            raise RuntimeError("uninstall.cmd needs Windows line ends.")
        with zipfile.ZipFile(path, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            # Do not let the temporary executable's local clock time change the digest.
            z.writestr(zipfile.ZipInfo(entry), (Path(work) / "RomRedux.exe").read_bytes(),
                       compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
            z.writestr(zipfile.ZipInfo(remover), text, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
        with zipfile.ZipFile(path) as z:
            # Every updater since 0.6.1 takes the one RomRedux.exe and leaves other files alone.
            if z.namelist() != [entry, remover] or z.testzip() is not None:
                raise RuntimeError("Unexpected contents of the Windows ZIP.")
        print(f"   {path.name} · {path.stat().st_size / 1e6:.1f} MB")
        setup(Path(work) / "RomRedux.exe", dest, version)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("out", type=Path)
    opt = args.parse_args()
    version = ET.parse(WIN).findtext(".//Version")
    if version != package_cross.version():
        raise ValueError("Both projects must have the same version.")
    if os.name != "nt":
        raise RuntimeError("Use Windows to build all packages.")
    package_cross.mac_bundle.signer()
    makensis()
    # The licence texts inside the programs must belong to the packages this build uses.
    subprocess.run([sys.executable, str(ROOT / "tools/notices.py"), "--check"], check=True)
    dest = opt.out.resolve()
    dest.mkdir(parents=True, exist_ok=True)
    if any(dest.iterdir()):
        raise FileExistsError("Use an empty output folder.")
    print("RomRedux", version)
    windows(dest, version)
    package_cross.build(str(dest))
    packages = sorted(dest.iterdir())
    if len(packages) != 6 or any(not p.is_file() for p in packages):
        raise RuntimeError("Expected the setup and five release archives.")
    with (dest / "SHA256SUMS.txt").open("x", encoding="ascii", newline="\n") as sums:
        for path in packages:
            with path.open("rb") as f:
                sums.write(f"{hashlib.file_digest(f, 'sha256').hexdigest()}  {path.name}\n")


if __name__ == "__main__":
    main()
