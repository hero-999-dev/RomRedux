"""Assemble and ad hoc sign the two self-contained macOS applications on Windows.

The Apple seal authenticates the inventory's integrity, not the publisher.
All work is done on disposable copies. No keychain, network or signing identity.
"""
import hashlib
import json
import mmap
import os
from pathlib import Path
import plistlib
import shutil
import subprocess

from mac_check import check_bundle, managed_inventory, EXECUTABLE, INVENTORY, LIBRARIES


# Official apple-codesign/0.29.0 x86_64-pc-windows-msvc release.
SIGNER_SHA256 = "4763d9e8a66a01a5cff91ad77071ec8a7032f2ebd103ba78fccddab397bb5dea"


def signer():
    cache = Path(__file__).resolve().parents[1] / "cross/bin/tools/apple-codesign-0.29.0/rcodesign.exe"
    program = os.environ.get("ROMREDUX_RCODESIGN") or (cache if cache.is_file() else shutil.which("rcodesign.exe"))
    if not program or not Path(program).is_file():
        raise FileNotFoundError("Set ROMREDUX_RCODESIGN to the official 0.29.0 Windows x64 rcodesign.exe (see TEST.md).")
    path = Path(program).resolve(strict=True)
    with path.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != SIGNER_SHA256:
            raise ValueError("Unexpected rcodesign binary. See TEST.md for the pinned Windows build.")
    return path


def sign(program, directory, *arguments):
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(("RCODESIGN_", "APPLE_"))}
    run = subprocess.run([program, "--config-file", "/dev/null", "sign", "--timestamp-url", "none", *arguments],
                         cwd=directory, env=env, capture_output=True, timeout=180)
    if run.returncode:
        raise RuntimeError(run.stderr.decode("utf-8", "replace")[-2000:])


def build(source, app, rid, info, icon):
    tool = signer()
    app.mkdir()
    contents = app / "Contents"
    macos = contents / "MacOS"
    macos.mkdir(parents=True)
    (contents / "Resources").mkdir()
    (contents / "Info.plist").write_bytes(info)
    (contents / "PkgInfo").write_bytes(b"APPL????")
    (contents / "Resources/RomRedux.icns").write_bytes(icon)

    frameworks = contents / "Frameworks"
    frameworks.mkdir()
    if {p.name for p in source.iterdir()} != {"RomRedux", *LIBRARIES}:
        raise ValueError(f"{rid} requires the single-file app and three native libraries")
    for path in source.iterdir():
        if path.is_symlink() or not path.is_file() or path.resolve().parent != source.resolve():
            raise ValueError(f"Unexpected publish entry: {path.name}")
        target = macos if path.name == "RomRedux" else frameworks
        if target == frameworks:
            with path.open("rb") as stream:
                if hashlib.file_digest(stream, "sha256").hexdigest() != LIBRARIES[path.name]:
                    raise ValueError(f"Unexpected native library: {path.name}")
        shutil.copyfile(path, target / path.name)

    version = plistlib.loads(info)["CFBundleShortVersionString"]
    with (contents / EXECUTABLE).open("rb") as stream, mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as apphost:
        managed = managed_inventory(apphost, rid, version)
    files = {}
    for path in sorted(contents.rglob("*")):
        name = path.relative_to(contents).as_posix()
        if path.is_file() and name != EXECUTABLE:
            with path.open("rb") as data:
                files["Contents/" + name] = hashlib.file_digest(data, "sha256").hexdigest()
    manifest = {"Version": version, "Rid": rid, "MacSeal": 2, "Files": files, "Managed": managed}
    (contents / INVENTORY).write_text(json.dumps(manifest, sort_keys=True), encoding="utf-8")

    # Sign the complete app once. Preserve all nested signatures verbatim. Each
    # library must still have a nested code entry in the resulting resource seal.
    sign(tool, app.parent, "--shallow", "--exclude", "**", app.name)
    payload = {p.relative_to(contents).as_posix(): p.read_bytes() for p in contents.rglob("*") if p.is_file()}
    return check_bundle(payload, rid, version)
