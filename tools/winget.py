"""Write the winget manifests of one release and check them, without uploading anything.

Run on Windows: python tools/winget.py <RomRedux-Windows.zip of that release> <new output folder>
The ZIP must be the published one: its SHA-256 goes into the manifest. The three files belong in
manifests/h/hero-999-dev/RomRedux/<version>/ of microsoft/winget-pkgs.
"""
from pathlib import Path
import argparse
import hashlib
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
ID = "hero-999-dev.RomRedux"  # src/Winget.cs knows its copy by the same name
SCHEMA = "1.28.0"
HOME = "https://github.com/hero-999-dev/RomRedux"


def manifests(version, digest):
    def head(kind):
        return (f"# yaml-language-server: $schema=https://aka.ms/winget-manifest.{kind}.{SCHEMA}.schema.json\n\n"
                f"PackageIdentifier: {ID}\nPackageVersion: {version}\n")

    def tail(kind):
        return f"ManifestType: {kind}\nManifestVersion: {SCHEMA}\n"

    return {
        f"{ID}.yaml": head("version") + "DefaultLocale: en-US\n" + tail("version"),
        f"{ID}.installer.yaml": head("installer") + f"""InstallerType: zip
NestedInstallerType: portable
NestedInstallerFiles:
- RelativeFilePath: RomRedux\\RomRedux.exe
  PortableCommandAlias: romredux
MinimumOSVersion: 10.0.17763.0
Installers:
- Architecture: x64
  InstallerUrl: {HOME}/releases/download/v{version}/RomRedux-Windows.zip
  InstallerSha256: {digest.upper()}
""" + tail("installer"),
        f"{ID}.locale.en-US.yaml": head("defaultLocale") + f"""PackageLocale: en-US
Publisher: hero-999-dev
PublisherUrl: https://github.com/hero-999-dev
PublisherSupportUrl: {HOME}/issues
PackageName: RomRedux
PackageUrl: {HOME}
License: MIT
LicenseUrl: {HOME}/blob/v{version}/LICENSE
ShortDescription: Frees disk space by compressing games and programs in place; they keep working as before.
Description: >-
  RomRedux uses the compression built into Windows (WOF) to shrink games, programs and other folders where they are.
  It estimates the saving first, skips files that would not shrink, remembers what was compressed and can bring
  everything back to its normal size.
Tags:
- compression
- disk-space
- games
- ntfs
- wof
ReleaseNotesUrl: {HOME}/releases/tag/v{version}
""" + tail("defaultLocale"),
    }


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("archive", type=Path)
    args.add_argument("out", type=Path)
    opt = args.parse_args()
    version = ET.parse(ROOT / "src/RomRedux.csproj").findtext(".//Version")
    with zipfile.ZipFile(opt.archive) as z:
        if "RomRedux/RomRedux.exe" not in z.namelist():
            raise ValueError("This is not the Windows package.")
    digest = hashlib.sha256(opt.archive.read_bytes()).hexdigest()
    opt.out.mkdir(parents=True, exist_ok=True)
    if any(opt.out.iterdir()):
        raise FileExistsError("Use an empty output folder.")
    for name, body in manifests(version, digest).items():
        (opt.out / name).write_bytes(body.encode("utf-8"))
    return subprocess.run(["winget", "validate", "--manifest", str(opt.out)]).returncode


if __name__ == "__main__":
    sys.exit(main())
