"""Offline release checks. All damage samples are in memory, never in the supplied archives."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import plistlib
import sys
import struct
import tarfile
import subprocess
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import mac_check as mac


def unsafe_members(rid):
    """Check that the archive reader refuses unsafe entries before any file extraction."""
    failures = []
    with tempfile.TemporaryDirectory(prefix="romredux-members-") as work:
        path = Path(work) / "sample.tar.gz"
        for label, name, kind, mode, reason in [
            ("symbolic link", mac.PREFIX + mac.EXECUTABLE, tarfile.SYMTYPE, 0o755, "unsafe member"),
            ("hard link", mac.PREFIX + mac.INVENTORY, tarfile.LNKTYPE, 0o644, "unsafe member"),
            ("parent segment", mac.PREFIX + "../personal.txt", tarfile.REGTYPE, 0o644, "unsafe member"),
            ("absolute path", "/RomRedux.app/Contents/Info.plist", tarfile.REGTYPE, 0o644, "unsafe member"),
            ("mixed separators", mac.PREFIX + "MacOS\\RomRedux", tarfile.REGTYPE, 0o755, "unsafe member"),
            ("non-executable host", mac.PREFIX + mac.EXECUTABLE, tarfile.REGTYPE, 0o644, "permissions"),
            ("non-executable library", mac.PREFIX + "Frameworks/libSkiaSharp.dylib", tarfile.REGTYPE, 0o644, "permissions"),
            ("executable inventory", mac.PREFIX + mac.INVENTORY, tarfile.REGTYPE, 0o755, "permissions"),
            ("duplicate name", "README.txt", tarfile.REGTYPE, 0o644, "unsafe member"),
            ("case collision", "readme.txt", tarfile.REGTYPE, 0o644, "unsafe member"),
        ]:
            with tarfile.open(path, "w:gz") as archive:
                readme = tarfile.TarInfo("README.txt")
                readme.size = 1
                archive.addfile(readme, io.BytesIO(b"x"))
                fake = tarfile.TarInfo(name)
                fake.mode, fake.type = mode, kind
                if kind in (tarfile.SYMTYPE, tarfile.LNKTYPE):
                    fake.linkname = "README.txt"
                else:
                    fake.size = 1
                archive.addfile(fake, io.BytesIO(b"x"))
            try:
                mac.check_archive(path, rid, "0.6.10")
            except ValueError as exc:
                if reason not in str(exc):
                    raise
                failures.append(label)
            else:
                raise AssertionError(f"Detection failed: {label}")
    return failures


def run(path, rid):
    stats = mac.check_archive(path, rid, "0.6.10")
    with tarfile.open(path, "r:gz") as archive:
        data = {m.name[len(mac.PREFIX):]: archive.extractfile(m).read()
                for m in archive if m.name.startswith(mac.PREFIX)}
    stats["nativeCodesign"] = "not run"
    if sys.platform == "darwin":
        # Verify the exact data just checked. No application launch, install or policy change.
        with tempfile.TemporaryDirectory(prefix="romredux-seal-") as work:
            app = Path(work) / "RomRedux.app"
            for name, blob in data.items():
                item = app / "Contents" / name
                item.parent.mkdir(parents=True, exist_ok=True)
                with item.open("xb") as out:
                    out.write(blob)
                executable = name == mac.EXECUTABLE or name in mac.FRAMEWORKS
                os.chmod(item, 0o755 if executable else 0o644)
            subprocess.run(["/usr/bin/codesign", "--verify", "--deep", "--strict", "--all-architectures",
                            f'-R=identifier "{mac.IDENTIFIER}"', app], check=True, timeout=30)
            stats["nativeCodesign"] = "passed"
    failures = []

    def refuse(label, changes, target=rid):
        sample = dict(data)
        for key, value in changes.items():
            if value is None:
                del sample[key]
            else:
                sample[key] = value
        try:
            mac.check_bundle(sample, target, "0.6.10")
        except ValueError:
            failures.append(label)
            return
        raise AssertionError(f"Detection failed: {label}")

    def flip(name, position):
        raw = data[name]
        return raw[:position] + bytes([raw[position] ^ 1]) + raw[position + 1:]

    host = mac.EXECUTABLE
    data[host] = bytearray(data[host])
    entries = mac.embedded_files(data[host])
    lib = "Frameworks/libAvaloniaNative.dylib"

    def change_host(label, position, update=None):
        data[host][position] ^= 1
        try:
            refuse(label, update() if update else {})
        finally:
            data[host][position] ^= 1

    seal = mac.RESOURCES
    index = mac.INVENTORY
    other = "osx-x64" if rid == "osx-arm64" else "osx-arm64"
    refuse("wrong architecture", {}, other)
    refuse("missing resource seal", {seal: None})
    refuse("missing manifest", {index: None})
    refuse("missing app host", {host: None})
    refuse("private extra file", {"MacOS/personal.txt": b"user data"})
    refuse("extra file in signature directory", {"_CodeSignature/personal.txt": b"user data"})
    refuse("legacy app host files", {host + ".dll": b"old"})
    refuse("legacy runtime", {"MacOS/libhostfxr.dylib": b"old"})
    refuse("extra file in Frameworks", {"Frameworks/notes.txt": b"user data"})
    refuse("missing framework", {lib: None})
    refuse("library under MacOS", {lib: None, "MacOS/libAvaloniaNative.dylib": data[lib]})
    change_host("changed executable page", 16384)
    marker = data[host].find(mac.SDK_MARKER)
    change_host("invalid SDK marker", marker)
    header = struct.unpack_from("<Q", data[host], marker - 8)[0]
    change_host("invalid SDK format", header)
    change_host("invalid SDK count", header + 8)
    change_host("changed assembly", entries["RomRedux.dll"][0] + 1024)
    change_host("changed dependency", entries["Avalonia.Base.dll"][0] + 1024)
    change_host("changed runtime settings", entries["RomRedux.runtimeconfig.json"][0])
    change_host("changed dependencies manifest", entries["RomRedux.deps.json"][0])
    start, size = entries["RomRedux.deps.json"]
    original = data[host][start:start + size]
    replacement = original.replace(b'"runtime":', b'"native" :', 1)
    if original == replacement or len(replacement) != size:
        raise AssertionError("unexpected dependencies manifest")
    data[host][start:start + size] = replacement
    try:
        try:
            mac.managed_inventory(data[host], rid, "0.6.10")
        except ValueError as exc:
            if "app-local native probes" not in str(exc):
                raise
            failures.append("startup dependency in the wrong directory")
        else:
            raise AssertionError("native probe accepted")
    finally:
        data[host][start:start + size] = original

    # In the main ad hoc signature this wrapper is required and has an empty payload.
    cms = data[host].rfind(bytes.fromhex("fade0b0100000008"))
    assert cms > header
    change_host("malformed CMS wrapper", cms)
    refuse("changed library", {lib: flip(lib, 16384)})
    refuse("changed icon", {"Resources/RomRedux.icns": flip("Resources/RomRedux.icns", 32)})
    refuse("changed bundle metadata", {"Info.plist": data["Info.plist"].replace(b"0.6.10", b"0.7.0")})
    refuse("changed manifest bytes", {index: data[index] + b" "})
    refuse("changed resource seal bytes", {seal: data[seal] + b" "})
    apple = plistlib.loads(data[seal])
    del apple["files2"][lib]
    refuse("unsealed library", {seal: plistlib.dumps(apple)})
    apple = plistlib.loads(data[seal])
    apple["files2"][lib]["requirement"] = ""
    refuse("missing library requirement", {seal: plistlib.dumps(apple)})
    inventory = json.loads(data[index])
    inventory["MacSeal"] = 1
    refuse("obsolete inventory layout", {index: json.dumps(inventory).encode()})
    inventory = json.loads(data[index])
    del inventory["Managed"]["RomRedux.dll"]
    refuse("incomplete embedded inventory", {index: json.dumps(inventory).encode()})
    inventory = json.loads(data[index])
    inventory["Files"]["Contents/" + host] = hashlib.sha256(data[host]).hexdigest()
    refuse("substituted host inventory", {index: json.dumps(inventory).encode()})
    def updated_manifest():
        inventory = json.loads(data[index])
        inventory["Managed"] = mac.managed_inventory(data[host], rid, "0.6.10")
        return {index: json.dumps(inventory).encode()}

    change_host("edited assembly and matching local manifest", entries["RomRedux.dll"][0] + 1024, updated_manifest)
    inventory = json.loads(data[index])
    replacement = flip(lib, 16384)
    inventory["Files"]["Contents/" + lib] = hashlib.sha256(replacement).hexdigest()
    refuse("edited library and matching local manifest", {lib: replacement, index: json.dumps(inventory).encode()})
    # Altering an outer list must never authorize a changed application resource.
    inventory = json.loads(data[index])
    content = data["Info.plist"].replace(b"</plist>", b" </plist>")
    inventory["Files"]["Contents/Info.plist"] = hashlib.sha256(content).hexdigest()
    refuse("edited Info.plist and matching local manifest",
           {"Info.plist": content, index: json.dumps(inventory).encode()})
    if mac.check_bundle(data, rid, "0.6.10")["dll"] != stats["dll"]:
        raise AssertionError("positive control after damage cases")
    with path.open("rb") as stream:
        return dict(stats, sha256=hashlib.file_digest(stream, "sha256").hexdigest(),
                    rejected=failures, rejectedArchiveSamples=unsafe_members(rid))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    folder = parser.parse_args().folder
    result = {rid: run(folder / ("RomRedux-macOS-" + platform + "-App.tar.gz"), rid)
              for rid, platform in [("osx-arm64", "AppleSilicon"), ("osx-x64", "Intel")]}
    print(json.dumps(result, indent=2))
