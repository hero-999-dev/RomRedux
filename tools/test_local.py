"""Run local tests in fresh scratch folders and keep only explicitly requested output.

Windows: python tools/test_local.py [--archive path/to/RomRedux-Windows.zip]
No profile is imported. Scratch directories are unique to the current process.
"""
from pathlib import Path
import argparse
import filecmp
import os
import shutil
import stat
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]


def run(args, env, timeout=900):
    print(">", " ".join(map(str, args)), flush=True)
    subprocess.run(args, cwd=ROOT, env=env, check=True, timeout=timeout)


def check_app(published, tracked):
    """Release check with the same SDK and dependencies as the developer copy."""
    names = ("RomRedux.exe", "RomRedux.dll", "RomRedux.deps.json", "RomRedux.runtimeconfig.json")
    if tracked.is_symlink() or tracked.is_junction():
        raise RuntimeError("The developer folder is redirected.")
    for name in names:
        source, target = published / name, tracked / name
        if (not target.is_file() or target.is_symlink() or
                not filecmp.cmp(source, target, shallow=False)):
            raise RuntimeError(f"app/{name} differs from the clean release build.")
    print("All four developer files match the clean release build.", flush=True)


def check_scratch(folder, parent, identity):
    # The protection tests deliberately create links. Only links pointing to
    # another fixture in this very run are expected. Never descend into one.
    if (folder.parent != parent or folder.resolve(strict=True) != folder or
            not folder.name.startswith("rr-local-") or not folder.stat().st_ino or
            (folder.stat().st_dev, folder.stat().st_ino) != identity):
        raise RuntimeError("The scratch directory changed. Preserving it for inspection.")
    stack = [folder]
    while stack:
        for child in stack.pop().iterdir():
            st = child.lstat()
            if st.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT:
                if not (child.is_junction() or child.is_symlink()) or not child.resolve().is_relative_to(folder):
                    raise RuntimeError("Unexpected link. Preserving scratch files.")
            elif stat.S_ISDIR(st.st_mode):
                stack.append(child)


def finish_scratch(folder, parent, identity):
    check_scratch(folder, parent, identity)
    # This one known test intentionally verifies that a 1 MiB zero-filled NTFS
    # fixture stays read-only. Only remove the flag on that specific fixture.
    for sample in folder.glob("rr-attributes-*/ReadOnly/sample.bin"):
        st = sample.lstat()
        if (sample.resolve() != sample or not sample.is_relative_to(folder) or
                st.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT or
                st.st_nlink != 1 or st.st_size != 1 << 20 or sample.read_bytes() != bytes(1 << 20)):
            raise RuntimeError("The read-only fixture changed. Preserving scratch files.")
        if st.st_file_attributes & stat.FILE_ATTRIBUTE_READONLY:
            sample.chmod(stat.S_IWRITE)
    check_scratch(folder, parent, identity)
    shutil.rmtree(folder)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, help="Also test the Windows package and weekly worker")
    parser.add_argument("--pictures", type=Path, help="New folder for UI snapshots")
    parser.add_argument("--check-app", action="store_true", help="Compare app/ with this build using the same SDK")
    args = parser.parse_args()
    if sys.platform != "win32" or sys.version_info < (3, 12):
        parser.error("Use Windows, NTFS and Python 3.12 or later.")
    archive = args.archive.resolve(strict=True) if args.archive else None
    if args.pictures:
        args.pictures.mkdir(parents=True, exist_ok=False)
    parent = Path(tempfile.gettempdir()).resolve(strict=True)
    folder = Path(tempfile.mkdtemp(prefix="rr-local-", dir=parent))
    identity = (folder.stat().st_dev, folder.stat().st_ino)
    try:
        check_scratch(folder, parent, identity)
        env = dict(os.environ, TEMP=str(folder), TMP=str(folder), TMPDIR=str(folder),
                   ROMREDUX_LANG="tr", ROMREDUX_DISABLE_UPDATE_CHECK="1",
                   DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1",
                   DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER="1", UseSharedCompilation="false",
                   DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(folder / "bundle"))
        windows = folder / "win"
        dll = windows / "RomRedux.dll"
        driver = folder / "protection"
        ui = ROOT / "tests/Ui/bin/Release/net10.0/RomRedux.UiTests.dll"
        dotnet = ["-c", "Release", "--nologo", "-v", "q", "--disable-build-servers"]

        def test(name, *extra):
            run(["pwsh", "-NoProfile", "-File", ROOT / "tests" / f"Test-{name}.ps1", "-Dll", dll, *extra], env)

        run(["dotnet", "publish", "src/RomRedux.csproj", *dotnet, "-o", windows], env)
        if args.check_app:
            check_app(windows, ROOT / "app")
        run(["dotnet", "build", "tests/Ui/RomRedux.UiTests.csproj", *dotnet], env)
        run(["dotnet", "publish", "tests/Protection/RomRedux.ProtectionTests.csproj",
             *dotnet, "-r", "win-x64", "--no-self-contained", f"-p:RomReduxAssembly={dll}", "-o", driver], env)
        for name in ("Engine", "WindowsFeatures", "WindowsGains", "WindowsAttributes", "WindowsProfile", "WindowsRetention"):
            test(name)
        for theme in ("light", "dark"):
            pictures = []
            if args.pictures:
                out = args.pictures.resolve() / theme
                out.mkdir()
                pictures = ["-Pictures", out]
            test("WindowsUi", "-Theme", theme, *pictures)
            test("WindowsReview", "-Folder", folder / theme, "-Theme", theme, *pictures)
            test("WindowsIdle", "-Folder", folder / ("idle-" + theme), "-Theme", theme, *pictures)
        test("Protection", "-Driver", driver / "RomRedux.UiTests.exe")
        run(["dotnet", "run", "--file", "tests/WindowsFileUse.cs", "-c", "Release"], env)
        for mode in ("features", "space-review", "idle-savings", "release-checks"):
            run(["dotnet", ui, "--" + mode, folder / mode], env)
        run(["dotnet", ui], env)
        if archive:
            test("WindowsWeekly", "-Archive", archive)
            install = folder / "install"
            install.mkdir()
            run(["dotnet", ui, "--update-test", archive, install], env)
    finally:
        # Never search for or clean up scratch data from an earlier run.
        finish_scratch(folder, parent, identity)
    print("Local checks passed. This run's scratch folder was removed.")


if __name__ == "__main__":
    main()
