"""Read-only, offline checks for RomRedux's two macOS archives, on any build host.

Checks the SDK bundle, SHA-256 page and resource seals, and the original libraries.
This is not a certificate trust or Gatekeeper test. Also run codesign on macOS.
"""
import argparse
import hashlib
import json
from pathlib import Path
import plistlib
import struct
import tarfile


EXECUTABLE = "MacOS/RomRedux"
RESOURCES = "_CodeSignature/CodeResources"
INVENTORY = "Resources/RomRedux.files.json"
IDENTIFIER = "app.romredux.RomRedux"
CPU = {"osx-arm64": 0x0100000C, "osx-x64": 0x01000007}
PREFIX = "RomRedux.app/Contents/"
SDK_MARKER = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
# The three original universal libraries from the pinned Avalonia/SkiaSharp packages.
# Review these inputs on dependency updates. Never replace their signatures when packaging.
LIBRARIES = {
    "libAvaloniaNative.dylib": "be066394a085cf72debfbe93084479b10ae5a3715175d30c23a73ce8c3db034f",
    "libHarfBuzzSharp.dylib": "b2d7d39a46954b3d7310540bdf393f398ac4194ee029b995deeb1db0c161c43d",
    "libSkiaSharp.dylib": "e09f07ae1df62ded475351f56d8dc8366cd679043f28b65d9dee597a5fd0da6c",
}
FRAMEWORKS = {"Frameworks/" + name for name in LIBRARIES}
CONTENTS = {EXECUTABLE, "Info.plist", "PkgInfo", "Resources/RomRedux.icns", RESOURCES, INVENTORY, *FRAMEWORKS}


def require(ok, label):
    if not ok:
        raise ValueError(f"Bad macOS bundle: {label}")


def digest(data):
    return hashlib.sha256(data).digest()


def embedded_files(data):
    """Read the SDK 6.0 single-file table without loading or extracting candidate code."""
    marker = data.find(SDK_MARKER)
    require(marker >= 8, "missing .NET bundle marker")
    header, = struct.unpack_from("<Q", data, marker - 8)
    require(marker + len(SDK_MARKER) < header <= len(data) - 12, "invalid .NET bundle offset")
    major, minor, count = struct.unpack_from("<III", data, header)
    require((major, minor) == (6, 0) and 3 <= count <= 4096, "unsupported .NET bundle")
    cursor = header + 12

    def name():
        nonlocal cursor
        # The SDK writes a 7-bit length. No current bundle name needs a second byte.
        require(cursor < len(data) and 0 < data[cursor] < 128, "invalid .NET string length")
        length = data[cursor]
        cursor += length + 1
        require(cursor <= len(data), "truncated .NET name")
        return data[cursor - length:cursor].decode("utf-8")

    name()  # bundle ID
    require(cursor + 40 <= len(data), "truncated .NET header")
    deps, size, config, length, flags = struct.unpack_from("<5q", data, cursor)
    require(flags == 0, "unexpected .NET extraction flags")
    cursor += 40
    entries = {}
    seen = set()
    end = marker + len(SDK_MARKER)
    for _ in range(count):
        require(cursor + 25 <= len(data), "truncated .NET file table")
        start, n, compressed, kind = struct.unpack_from("<qqqB", data, cursor)
        cursor += 25
        key = name()
        require(start >= end and n > 0 and start + n <= header and compressed == 0, f"invalid extent {key}")
        require(not any(c in key for c in "/\\:\0") and key.casefold() not in seen, f"unsafe .NET name {key}")
        require((kind == 1 and key.endswith(".dll")) or
                (kind == 3 and key == "RomRedux.deps.json" and (start, n) == (deps, size)) or
                (kind == 4 and key == "RomRedux.runtimeconfig.json" and (start, n) == (config, length)),
                f"unexpected .NET entry {key}")
        entries[key] = (start, n)
        seen.add(key.casefold())
        end = start + n
    require({"RomRedux.dll", "RomRedux.deps.json", "RomRedux.runtimeconfig.json"} <= entries.keys(),
            "missing .NET metadata")
    return entries


def managed_inventory(data, rid, version):
    entries = embedded_files(data)

    def metadata(key):
        start, n = entries[key]
        return json.loads(data[start:start + n])

    deps = metadata("RomRedux.deps.json")
    target = deps["runtimeTarget"]["name"]
    require(target == ".NETCoreApp,Version=v10.0/" + rid and "RomRedux/" + version in deps["targets"][target]
            and metadata("RomRedux.runtimeconfig.json")["runtimeOptions"]["tfm"] == "net10.0",
            "wrong .NET version or platform")
    # The host can probe native assets before Main. They must be bound explicitly
    # from Frameworks, never looked up next to the executable or via a package cache.
    require(not any(lib.get("native") or any(asset.get("assetType") == "native"
                    for asset in lib.get("runtimeTargets", {}).values())
                    for lib in deps["targets"][target].values()), "app-local native probes")
    return {name: digest(memoryview(data)[start:start + size]).hex() for name, (start, size) in entries.items()}


def slices(data):
    require(len(data) >= 32, "truncated Mach-O header")
    # Fat libraries from Avalonia contain both x86_64 and arm64 code.
    if data[:4] == b"\xca\xfe\xba\xbe":
        count, = struct.unpack_from(">I", data, 4)
        require(count == 2, "unexpected universal binary")
        end = 8 + 20 * count
        require(len(data) >= end, "truncated universal binary")
        for index in range(count):
            cpu, _, offset, size, _ = struct.unpack_from(">5I", data, 8 + 20 * index)
            require(offset >= end and size >= 32 and offset + size <= len(data), "bad universal slice")
            end = offset + size
            yield cpu, memoryview(data)[offset:offset + size]
    else:
        yield struct.unpack_from("<I", data, 4)[0], memoryview(data)


def code_directory(data, cpu, external):
    """Check page digests and the binding to the Info.plist and resource envelope."""
    magic, arch, _, _, count, load_size = struct.unpack_from("<6I", data)
    require(magic == 0xFEEDFACF and arch == cpu and 32 + load_size <= len(data), "Mach-O header")
    at, signature = 32, None
    bound = dict(external)
    for _ in range(count):
        require(at + 8 <= 32 + load_size, "truncated load command")
        command, length = struct.unpack_from("<II", data, at)
        require(length >= 8 and at + length <= 32 + load_size, "load command")
        if command == 0x1D:  # LC_CODE_SIGNATURE
            require(signature is None and length == 16, "signature command")
            offset, size = struct.unpack_from("<II", data, at + 8)
            require(size >= 12 and offset >= 32 + load_size and offset + size == len(data), "signature extent")
            signature = data[offset:]
        elif command == 0x19:  # LC_SEGMENT_64
            require(length >= 72, "segment extent")
            sections, = struct.unpack_from("<I", data, at + 64)
            require(72 + 80 * sections == length, "section table")
            for index in range(sections):
                section = at + 72 + 80 * index
                name, segment, _, extent, pos = struct.unpack_from("<16s16sQQI", data, section)
                if name.rstrip(b"\0") == b"__info_plist" and segment.rstrip(b"\0") == b"__TEXT":
                    require(1 not in bound and pos + extent <= len(data), "embedded Info.plist")
                    bound[1] = data[pos:pos + extent]
        at += length
    require(at == 32 + load_size and signature is not None, "absent signature")
    magic, size, count = struct.unpack_from(">3I", signature)
    require(magic == 0xFADE0CC0 and 12 + count * 8 <= size <= len(signature), "embedded signature")
    blobs = {}
    end = 12 + count * 8
    for i in range(count):
        slot, pos = struct.unpack_from(">II", signature, 12 + i * 8)
        require(end <= pos <= size - 8, "signature blob offset")
        _, length = struct.unpack_from(">II", signature, pos)
        require(slot not in blobs and 8 <= length <= size - pos, "signature blob")
        end = pos + length
        blobs[slot] = signature[pos:pos + length]
    require(set(blobs) == {0, 2, 0x10000} and len(blobs[0]) >= 44, "unexpected signature slots")
    wrapper = blobs[0x10000]
    require(struct.unpack_from(">I", wrapper)[0] == 0xFADE0B01, "invalid CMS wrapper")
    cms_size = len(wrapper) - 8
    cd = blobs[0]
    magic, _, _, flags, start, ident, special, pages, limit = struct.unpack_from(">9I", cd)
    hash_size, algorithm, _, power = struct.unpack_from(">4B", cd, 36)
    require(magic == 0xFADE0C02 and (hash_size, algorithm) == (32, 2), "SHA-256 CodeDirectory")
    require(bool(flags & 2) == (cms_size == 0), "ad hoc flag / CMS data mismatch")
    require(12 <= power <= 16 and limit == offset, "signed length")
    chunk = 1 << power
    require(pages == (limit + chunk - 1) // chunk and start + 32 * pages == len(cd), "page table")
    require(0 < ident < start - 32 * special and special <= 7, "slot table")
    name = bytes(cd[ident:start - 32 * special]).split(b"\0", 1)[0].decode("utf-8")
    if external:
        require(name == IDENTIFIER, "main code identifier")
    for p in range(pages):
        actual = digest(data[p * chunk:min(limit, (p + 1) * chunk)])
        require(actual == cd[start + p * 32:start + (p + 1) * 32], f"code page {p}")
    sources = {i: b for i, b in blobs.items() if 1 <= i <= 7}
    sources.update(bound)
    require(special >= max(sources), "special slot count")
    for i in range(1, special + 1):
        wanted = digest(sources[i]) if i in sources else bytes(32)
        require(wanted == cd[start - i * 32:start - (i - 1) * 32], f"signature slot {i}")
    return digest(cd)[:20], pages, name, cms_size


def check_bundle(data, rid, version):
    """Require an exact manifest and a complete Apple resource seal with no path exemptions."""
    require(data.keys() == CONTENTS and rid in CPU, "unexpected file set or platform")
    info = plistlib.loads(data["Info.plist"])
    require(info["CFBundleExecutable"] == "RomRedux" and info["CFBundleIdentifier"] == IDENTIFIER and
            info["CFBundleVersion"] == info["CFBundleShortVersionString"] == version and
            info["CFBundlePackageType"] == "APPL" and data["PkgInfo"] == b"APPL????", "app identity")
    manifest = json.loads(data[INVENTORY])
    require(manifest["Version"] == version and manifest["Rid"] == rid and manifest.get("MacSeal") == 2,
            "inventory identity")
    expected = {"Contents/" + k: digest(v).hex() for k, v in data.items() if k not in (EXECUTABLE, RESOURCES, INVENTORY)}
    require(manifest["Files"] == expected, "inventory contents")
    for lib, sha in LIBRARIES.items():
        require(expected["Contents/Frameworks/" + lib] == sha, f"changed dependency {lib}")
    managed = managed_inventory(data[EXECUTABLE], rid, version)
    require(manifest.get("Managed") == managed, "embedded inventory")
    seal = plistlib.loads(data[RESOURCES])["files2"]
    require(set(seal) == set(data) - {"Info.plist", "PkgInfo", EXECUTABLE, RESOURCES}, "resource coverage")
    native = binaries = pages = ad_hoc = 0
    for path, content in data.items():
        if path != EXECUTABLE and path not in FRAMEWORKS:
            if path in seal:
                require(seal[path] == {"hash2": digest(content)}, f"resource {path}")
            continue
        native += 1
        bound = {1: data["Info.plist"], 3: data[RESOURCES]} if path == EXECUTABLE else {}
        hashes, names = {}, set()
        local = path in (EXECUTABLE, "Frameworks/libAvaloniaNative.dylib")
        for cpu, image in slices(content):
            require(cpu in CPU.values() and cpu not in hashes, f"CPU type in {path}")
            hashes[cpu], count, name, cms_size = code_directory(image, cpu, bound)
            require((cms_size == 0) == local, f"unexpected signature kind for {path}")
            names.add(name)
            pages += count
            binaries += 1
            ad_hoc += int(local)
        if path == EXECUTABLE:
            require(set(hashes) == {CPU[rid]}, "wrong app host")
        else:
            require(set(hashes) == set(CPU.values()) and len(names) == 1, f"unexpected slices in {path}")
            entry = seal[path]
            require(set(entry) == {"cdhash", "requirement"} and entry["cdhash"] in hashes.values(),
                    f"nested signature {path}")
            if local:
                requirement = " or ".join(f'(cdhash H"{h.hex()}")' for h in hashes.values())
                require(entry["requirement"] == requirement, f"nested code {path}")
            else:
                require(f'identifier "{names.pop()}"' in entry["requirement"] and
                        "anchor apple generic" in entry["requirement"] and
                        'certificate leaf[subject.OU] = "UBF8T346G9"' in entry["requirement"], f"vendor code {path}")
    return {"rid": rid, "version": version, "inventory": len(expected), "sealedEntries": len(seal),
            "nativeFiles": native, "signedSlices": binaries, "verifiedPages": pages,
            "managedFiles": len(managed), "dll": managed["RomRedux.dll"],
            "adHocSlices": ad_hoc, "vendorCmsSlices": binaries - ad_hoc}


def check_archive(archive, rid, version):
    data = {}
    names = set()
    with tarfile.open(archive, "r:gz") as source:
        for m in source:
            name = m.name
            require(m.type in (tarfile.REGTYPE, tarfile.AREGTYPE) and not m.sparse
                    and name.casefold() not in names and "\\" not in name
                    and all(p not in ("", ".", "..") for p in name.split("/")), f"unsafe member {name}")
            names.add(name.casefold())
            if name in ("OKU-BENI.txt", "README.txt"):
                require(m.mode == 0o644 and 0 < m.size < 65536, "instruction permissions or size")
                continue
            require(name.startswith(PREFIX), f"outside bundle: {name}")
            key = name[len(PREFIX):]
            require(key in CONTENTS and 0 < m.size <= 128 * 1024 * 1024, f"unexpected file {name}")
            executable = key == EXECUTABLE or key in FRAMEWORKS
            require(m.mode == (0o755 if executable else 0o644), f"permissions for {name}")
            data[key] = source.extractfile(m).read()
    require({"oku-beni.txt", "readme.txt"} <= names, "missing instructions")
    return check_bundle(data, rid, version)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("rid", choices=CPU)
    parser.add_argument("--version", required=True)
    opt = parser.parse_args()
    print(json.dumps(check_archive(opt.archive, opt.rid, opt.version), indent=2))
