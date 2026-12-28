"""Prepare the winget request of the latest published release. Nothing is sent without --send.

    python tools/winget_request.py <new output folder>           prepares, checks and says what stands in the way
    python tools/winget_request.py <new output folder> --send    also opens the request on microsoft/winget-pkgs

--archive <RomRedux-Windows.zip> uses the copy on this computer instead of a download, if it is the published one.
Works on this computer with the signed-in gh; no access token is stored anywhere. --send refuses while the package
has not been accepted once, while another request is open, and when winget already has the version.
Add --tested only after a real "winget install --manifest" of these files; the request then says so.
"""
from pathlib import Path
import argparse
import hashlib
import json
import subprocess
import sys
import tempfile

import winget

REPO = "hero-999-dev/RomRedux"
UPSTREAM = "microsoft/winget-pkgs"
FORK = "hero-999-dev/winget-pkgs"
FOLDER = "manifests/h/hero-999-dev/RomRedux"
ASSET = "RomRedux-Windows.zip"


def gh(*args, data=None, timeout=120):
    done = subprocess.run(["gh", *args], input=None if data is None else json.dumps(data),
                          capture_output=True, text=True, encoding="utf-8", timeout=timeout)
    if done.returncode:
        raise RuntimeError(f"gh {args[0]} {args[1]}: {done.stderr.strip()}")
    return done.stdout


def api(path, data=None, method=None):
    args = ["api", path]
    if data is not None:
        args += ["--method", method or "POST", "--input", "-"]
    return json.loads(gh(*args, data=data))


def accepted():
    """The versions winget has; empty while the package is not accepted. Any other failure is an error, not 'none'."""
    try:
        found = api(f"repos/{UPSTREAM}/contents/{FOLDER}")
    except RuntimeError as e:
        if "HTTP 404" in str(e):
            return []
        raise
    return [item["name"] for item in found if item["type"] == "dir"]


def open_requests():
    found = json.loads(gh("pr", "list", "-R", UPSTREAM, "--state", "open", "--search", f"{winget.ID} in:title",
                          "--json", "number,title,url"))
    return [r for r in found if winget.ID.lower() in r["title"].lower()]


def published():
    """Version, digest and size of the Windows package in the latest public release."""
    release = api(f"repos/{REPO}/releases/latest")  # never a draft or a prerelease
    version = release["tag_name"].removeprefix("v")
    if not all(part.isdigit() for part in version.split(".")) or version.count(".") != 2:
        raise ValueError(f"Unexpected release tag {release['tag_name']}.")
    asset = next((a for a in release["assets"] if a["name"] == ASSET), None)
    if asset is None or not (asset.get("digest") or "").startswith("sha256:"):
        raise ValueError(f"{release['tag_name']} has no {ASSET} with a SHA-256.")
    return version, asset["digest"].removeprefix("sha256:").lower()


def check_package(version, digest, archive):
    """The published bytes: the copy built here when it is the same file, otherwise a fresh download."""
    if archive:
        with archive.open("rb") as f:
            if hashlib.file_digest(f, "sha256").hexdigest() != digest:
                raise ValueError(f"{archive} is not the package published as {version}.")
        return
    with tempfile.TemporaryDirectory(prefix="romredux-winget-") as work:
        gh("release", "download", f"v{version}", "-R", REPO, "-p", ASSET, "-D", work, timeout=1800)
        with (Path(work) / ASSET).open("rb") as f:
            if hashlib.file_digest(f, "sha256").hexdigest() != digest:
                raise ValueError("The downloaded package does not match the SHA-256 on GitHub.")


def body(version, tested):
    mark = "x" if tested else " "
    return f"""## 📖 Description
New version: RomRedux {version}. Release notes: https://github.com/{REPO}/releases/tag/v{version}

## 📦 Manifest Checklist

- [x] Checked that there aren't other open pull requests for the same manifest update/change
- [x] This PR only modifies one (1) manifest
- [x] Validated manifest locally with `winget validate --manifest <path>`
- [{mark}] Tested manifest locally with `winget install --manifest <path>`
- [x] Manifest conforms to the {winget.SCHEMA.rsplit('.', 1)[0]} schema
"""


def send(version, files, text):
    """One commit with the three files on a new branch of the fork, then the request. The big repository is not cloned."""
    branch, title = f"romredux-{version}", f"New version: {winget.ID} version {version}"
    gh("repo", "sync", FORK, "--source", UPSTREAM, "--branch", "master")
    base = api(f"repos/{FORK}/git/ref/heads/master")["object"]["sha"]
    tree = api(f"repos/{FORK}/git/trees", {
        "base_tree": api(f"repos/{FORK}/git/commits/{base}")["tree"]["sha"],
        "tree": [{"path": f"{FOLDER}/{version}/{name}", "mode": "100644", "type": "blob", "content": content}
                 for name, content in files.items()]})["sha"]
    who = {key: subprocess.run(["git", "config", f"user.{key}"], cwd=winget.ROOT, capture_output=True, text=True,
                               check=True).stdout.strip() for key in ("name", "email")}
    if not who["email"].endswith("@users.noreply.github.com"):
        raise RuntimeError("The commit address of this repository is not the private GitHub one.")
    commit = api(f"repos/{FORK}/git/commits", {"message": title, "tree": tree, "parents": [base], "author": who,
                                               "committer": who})["sha"]
    api(f"repos/{FORK}/git/refs", {"ref": f"refs/heads/{branch}", "sha": commit})
    return gh("pr", "create", "-R", UPSTREAM, "--base", "master", "--head", f"{FORK.split('/')[0]}:{branch}",
              "--title", title, "--body", text).strip()


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    args = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    args.add_argument("out", type=Path)
    args.add_argument("--archive", type=Path, help="local copy of the published Windows package, saves the download")
    args.add_argument("--send", action="store_true", help="open the request")
    args.add_argument("--tested", action="store_true", help="these manifests were really installed with winget")
    opt = args.parse_args()
    version, digest = published()
    print(f"Latest release: {version}\nSHA-256: {digest}")
    known, waiting, stops = accepted(), open_requests(), []
    if not known:
        stops.append("winget has not accepted the package yet.")
    if version in known:
        stops.append(f"winget already has {version}.")
    stops += [f"A request is open: {r['title']} {r['url']}" for r in waiting]

    check_package(version, digest, opt.archive)
    opt.out.mkdir(parents=True, exist_ok=True)
    if any(opt.out.iterdir()):
        raise FileExistsError("Use an empty output folder.")
    files = winget.manifests(version, digest)
    for name, content in files.items():
        (opt.out / name).write_bytes(content.encode("utf-8"))
    if subprocess.run(["winget", "validate", "--manifest", str(opt.out)]).returncode:
        raise RuntimeError("winget refused the manifests.")
    print("Manifests ready:", opt.out)
    for stop in stops:
        print("WAIT:", stop)
    if not opt.send:
        print("Nothing was sent.")
        return 0
    if stops:
        print("Not sent.")
        return 1
    print("Sent:", send(version, files, body(version, opt.tested)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
