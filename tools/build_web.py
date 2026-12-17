"""Builds the public web page from RomRedux.html, for Vercel.

    python3 tools/build_web.py        -> web/index.html

The page is the same file; only the document links change: the .md files are not on the site, so each one
points at the file in the GitHub repository instead. Download buttons already point at GitHub's releases.
"""
import os
import re

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = "https://github.com/hero-999-dev/RomRedux"


def main():
    with open(os.path.join(ROOT, "RomRedux.html"), encoding="utf-8") as f:
        page = f.read()
    page, links = re.subn(r'href="([A-Z]+(?:\.tr)?)\.md"', lambda m: f'href="{REPO}/blob/main/{m.group(1)}.md"', page)
    page = page.replace("Ayrıntı aynı klasördeki dosyalardadır.", "Ayrıntı GitHub deposundaki dosyalardadır.")
    if re.search(r'href="(?!https?:|#|mailto:)[^"]+"', page):
        raise SystemExit("A local link is left in the page: " + re.search(r'href="(?!https?:|#|mailto:)[^"]+"', page).group(0))
    out = os.path.join(ROOT, "web")
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "index.html"), "w", encoding="utf-8", newline="\n") as f:
        f.write(page)
    print(f"web/index.html · {len(page) // 1024} KB · {links} document links point at GitHub")


if __name__ == "__main__":
    main()
