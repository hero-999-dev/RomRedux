"""
Writes the licence (LICENSE) and the third-party notices each package carries inside its program file.

    python tools/notices.py           writes src/NOTICES.txt (Windows) and cross/NOTICES.txt (macOS, Linux)
    python tools/notices.py --check   exits 1 when a written file differs from what the installed packages give

The texts of .NET, SkiaSharp and HarfBuzzSharp are copied from the NuGet packages the build itself uses.
Avalonia, MicroCom and Tmds.DBus ship no licence file in their packages: their texts below were compared
with the licence file of each project's own repository on 21.12.2026 (licence.md, LICENSE, COPYING), and so
was the text of Inter, the font inside Avalonia.Fonts.Inter (LICENSE.txt). Compare again when a version changes.
"""
import os, pathlib, re, sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
PACKAGES = pathlib.Path(os.environ.get("NUGET_PACKAGES") or pathlib.Path.home() / ".nuget" / "packages")
RULE = "=" * 78

MIT = """Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE."""

INTER = """Copyright (c) 2016 The Inter Project Authors (https://github.com/rsms/inter)

This Font Software is licensed under the SIL Open Font License, Version 1.1.
This license is copied below, and is also available with a FAQ at:
http://scripts.sil.org/OFL

-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION AND CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE."""


def text(path):
    return path.read_bytes().decode("utf-8-sig").replace("\r\n", "\n").replace("\r", "\n").strip()


def newest(name, major=None):
    def key(p):
        return [int(n) for n in re.findall(r"\d+", p.name)]
    found = [p for p in (PACKAGES / name).iterdir() if p.is_dir() and (major is None or p.name.startswith(f"{major}."))]
    if not found:
        raise FileNotFoundError(f"{name} is not in the NuGet cache; build the project once first.")
    return max(found, key=key)


def one(folder, *names):
    for p in folder.iterdir():
        if p.name.casefold() in names:
            return text(p)
    raise FileNotFoundError(f"{folder}: {names[0]}")


def referenced(project):
    tree = ET.parse(project)
    return {r.get("Include"): r.get("Version") for r in tree.iter("PackageReference")}


def framework(project):
    return int(re.search(r"net(\d+)\.", ET.parse(project).findtext(".//TargetFramework")).group(1))


def part(title, body):
    return f"{RULE}\n{title}\n{RULE}\n\n{body}\n"


def dotnet(major, desktop):
    runtime = newest("microsoft.netcore.app.runtime.win-x64", major)
    out = [part(f".NET Runtime {major} · https://github.com/dotnet/runtime", one(runtime, "license.txt", "license"))]
    if desktop:
        forms = newest("microsoft.windowsdesktop.app.runtime.win-x64", major)
        out.append(part(f".NET Windows Desktop Runtime {major} (Windows Forms) · https://github.com/dotnet/winforms",
                        one(forms, "license.txt", "license")))
    out.append(part(".NET Runtime: third-party notices", one(runtime, "third-party-notices.txt")))
    return out


TMDS = """Copyright 2006 Alp Toker <alp@atoker.com>
Copyright 2010 Other Contributors
Copyright 2016 Tom Deseyn <tom.deseyn@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE."""


HEAD = f"""RomRedux: licences

{text(ROOT / "LICENSE")}

RomRedux is distributed together with the components below. Each one stays under
its own licence; the texts follow in full.
"""


def windows():
    project = ROOT / "src" / "RomRedux.csproj"
    return "\n".join([HEAD, *dotnet(framework(project), desktop=True)])


def cross():
    project = ROOT / "cross" / "RomRedux.Cross.csproj"
    refs = referenced(project)
    avalonia = refs["Avalonia"]
    parts = [HEAD]
    parts.append(part(f"Avalonia {avalonia} · https://github.com/AvaloniaUI/Avalonia",
                      f"The MIT License (MIT)\n\nCopyright (c) AvaloniaUI OÜ\nAll Rights Reserved\n\n{MIT}"))
    parts.append(part("Inter (the font inside Avalonia.Fonts.Inter) · https://github.com/rsms/inter", INTER))
    parts.append(part(f"MicroCom.Runtime {newest('microcom.runtime').name} · https://github.com/kekekeks/MicroCom",
                      f"MIT License\n\nCopyright (c) 2021 Nikita Tsukanov\n\n{MIT}"))
    parts.append(part(f"Tmds.DBus.Protocol {newest('tmds.dbus.protocol').name} · https://github.com/tmds/Tmds.DBus", TMDS))
    skia = newest("skiasharp")
    buzz = newest("harfbuzzsharp")
    parts.append(part(f"SkiaSharp {skia.name} and HarfBuzzSharp {buzz.name} · https://github.com/mono/SkiaSharp",
                      one(skia, "license.txt")))
    parts.append(part("SkiaSharp and HarfBuzzSharp: third-party notices (Skia, HarfBuzz, FreeType and others)",
                      one(newest("skiasharp.nativeassets.macos"), "third-party-notices.txt")))
    parts += dotnet(framework(project), desktop=False)
    return "\n".join(parts)


def main():
    check = "--check" in sys.argv
    bad = 0
    for path, body in ((ROOT / "src" / "NOTICES.txt", windows()), (ROOT / "cross" / "NOTICES.txt", cross())):
        data = body.encode("utf-8")
        if check:
            if not path.is_file() or path.read_bytes() != data:
                print(f"{path.relative_to(ROOT)} is out of date: run python tools/notices.py")
                bad = 1
        else:
            path.write_bytes(data)
            print(f"{path.relative_to(ROOT)} · {len(data) / 1024:.0f} KiB")
    return bad


if __name__ == "__main__":
    sys.exit(main())
