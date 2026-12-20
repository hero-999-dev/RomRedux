"""Build the standalone user guide. Developer notes and test output stay separate."""
from html.parser import HTMLParser
from pathlib import Path
import base64
import os
import re
import tempfile

ROOT = Path(__file__).resolve().parents[1]
GUIDE = "RomRedux-Guide.html"
LATEST = "https://github.com/hero-999-dev/RomRedux/releases/latest"


class GuideLinks(HTMLParser):
    def __init__(self):
        super().__init__()
        self.ids = set()
        self.references = set()
        self.downloads = 0

    def handle_starttag(self, tag, attrs):
        if tag in {"base", "form", "iframe", "embed", "object", "audio", "video"}:
            raise ValueError(f"Unexpected active element: {tag}")
        for key, value in attrs:
            if key == "id":
                if not value or value in self.ids:
                    raise ValueError("Missing or repeated id.")
                self.ids.add(value)
            if key in {"srcset", "ping", "action", "poster", "formaction"} or key.startswith("on"):
                raise ValueError("No external resources or event attributes allowed.")
            if key not in {"href", "src"}:
                continue
            if tag == "a" and value and value.startswith("#"):
                self.references.add(value[1:])
            elif tag == "a" and value == LATEST:
                self.downloads += 1
            elif tag in {"link", "img"} and value and value.startswith("data:image/png;base64,"):
                if not base64.b64decode(value.split(",", 1)[1], validate=True).startswith(b"\x89PNG\r\n\x1a\n"):
                    raise ValueError("Invalid embedded icon.")
            else:
                raise ValueError("Unexpected address in the user guide.")


def validate(page):
    # Reject known developer links, local paths and embedded machine-specific material.
    forbidden = (r"\.md\b|mailto:|file://|[a-z]:[\\/]|/(?:Users|home)/|(?:%USERPROFILE%|%APPDATA%)|"
                 r"RomRedux-Data|memory\.json|cross[/\\]bin|Sonuclar\.html|KorumaDenetimi\.html|"
                 r"[\w.+-]+@[\w.-]+\.[a-z]{2,}|(?:github_pat_|gh[pousr]_)[a-z0-9_]{15,}")
    # Discard data URLs and explicitly permitted HTTPS links before checking paths.
    plain = re.sub(r"data:image/png;base64,[a-zA-Z0-9+/=]+", "", page).replace(LATEST, "")
    if re.search(forbidden, plain, re.IGNORECASE) or re.search(r"https?://", plain, re.IGNORECASE):
        raise ValueError("Local, personal or development data in the guide.")
    links = GuideLinks()
    links.feed(page)
    links.close()
    if not links.downloads or links.references - links.ids:
        raise ValueError("Missing download link or unresolved section in the guide.")
    return links.downloads


def main():
    source = ROOT / GUIDE
    data = source.read_bytes()
    downloads = validate(data.decode("utf-8"))
    output = ROOT / "web"
    output.mkdir(exist_ok=True)
    if output.resolve() != output or output.is_symlink() or any(
            p.name != "index.html" or p.is_symlink() or not p.is_file() for p in output.iterdir()):
        raise ValueError("Use a dedicated web directory with no extra files.")
    with tempfile.NamedTemporaryFile(dir=output, delete=False) as f:
        f.write(data)
    try:
        os.replace(f.name, output / "index.html")
    finally:
        Path(f.name).unlink(missing_ok=True)
    print(f"web/index.html · {len(data)} bytes · {downloads} release links")


if __name__ == "__main__":
    main()
