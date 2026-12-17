# RomRedux

Shrinks the folders and files you pick in place, with Windows' own transparent compression (WOF, the
same mechanism as `compact /exe`). Files keep their names and locations, and programs open them exactly
as before; they just take less space on disk. It makes no archives, moves no files and deletes nothing.

The name stuck from a misunderstanding: what it compresses is not emulator ROMs but your computer's disk.

There are also macOS (Apple Silicon and Intel, APFS) and Linux (x64 and arm64, Btrfs) versions: the same
window, the same engine, the system's own compression. Details in `MAC.md` and in `macOS and Linux` below.

Download: https://github.com/hero-999-dev/RomRedux/releases/latest (Windows, macOS and Linux packages). The app
finds later versions itself; see `Updates`.

The window speaks eight languages: Türkçe, English, Deutsch, Français, Italiano, Español, Polski, Português. On
first launch it picks the system language (English if that one is not in the list); the `Language` box at the
bottom of the window changes it and remembers the choice. Report files are written in Turkish in every language.

Türkçe: [README.tr.md](README.tr.md)

## Documents

| File | What is in it |
|---|---|
| `README.md` | This file: install, use, rules, files, build. `README.tr.md` is the Turkish copy. |
| `RomRedux.html` | The project explained visually: mind maps, flows, a sketch of the window. Opens in a browser with a double click, needs no internet. (Turkish) |
| `MAC.md` | The macOS and Linux version: how a file is kept safe, what is never touched, packages, self-test. `MAC.tr.md` is the Turkish copy. |
| `PROMPT.md` | A ready text to rebuild the project from scratch with a single prompt. (Turkish) |
| `HANDOVER.md` | Handover note for an AI or developer seeing the project for the first time: architecture, fixed rules, traps. (Turkish) |
| `TEST.md` | Tests: how to run them, what they try, what they don't, what to check by hand. (Turkish) |
| `LOG.md` | Diary: what was asked, what was done, what was learned. (Turkish) |

## Install (on another computer)

Needs: Windows 10 or 11 and an NTFS drive. The easiest is `RomRedux-Windows.zip` from the GitHub release:
the single `RomRedux.exe` inside carries .NET 10 with it, nothing gets installed. The repository's `app\`
needs the .NET 10 Desktop Runtime.

1. Get the repository, one of:
   - `git clone https://github.com/hero-999-dev/RomRedux`,
   - or `Code > Download ZIP` on the repository page, then unzip it into a folder.
2. If the .NET 10 Desktop Runtime is missing, install it:
   `winget install Microsoft.DotNet.DesktopRuntime.10`
3. Run `app\RomRedux.exe`.

Good to know:

- On every launch the app quietly applies LZX to its own exe and dlls, once (a file unpacked from a zip
  arrives uncompressed; compression does not travel in an archive). The release exe goes from 107 MB to 42 MB
  on disk this way. On a non-NTFS drive, or if Windows refuses, it stays as it is and the app works the same.
- The app needs no installation; it runs wherever you put the folder. To remove it, delete the folder
  (compressed files stay compressed; `Decompress` them first if you want).
- Every computer gets its own memory: a `RomRedux-Data\<computer name>\` folder next to the exe is created on
  first launch and never goes into the repository. If the same copy (on a USB stick, say) is opened on several
  computers, each uses its own folder; lists, histories and reports don't mix.
- The exe is not signed. If it was downloaded as a ZIP, Windows may say "Windows protected your PC" on first
  launch (`More info > Run anyway`); a security program that watches behaviour may also stop it.
- The repository's `app\` is built from the same version as the source; you can build it yourself too
  (`Build` below).

## macOS and Linux

The packages are made on Windows: `python tools/package_cross.py <folder>` (needs the .NET 10 SDK). Output:

| Package | Runs on |
|---|---|
| `RomRedux-macOS-AppleSilicon.tar.gz` | M1 and later Macs |
| `RomRedux-macOS-Intel.tar.gz` | Intel Macs |
| `RomRedux-Linux-x64.tar.gz` | Ordinary Linux computers |
| `RomRedux-Linux-arm64.tar.gz` | ARM Linux (Raspberry Pi 4/5 64-bit, ARM laptops) |

In every package `README.txt` (English) and `OKU-BENI.txt` (Turkish) walk through the install. In short:

- **Mac:** drag `RomRedux.app` into Applications. RomRedux has no paid Apple developer signature, so macOS may
  say it "is damaged and can't be opened"; it is not damaged. Run once in Terminal:
  `xattr -dr com.apple.quarantine /Applications/RomRedux.app` and
  `codesign --force --deep -s - /Applications/RomRedux.app`. APFS only. Microsoft supports macOS 15, 26 and 27.
- **Linux:** `tar xzf …`, `cd RomRedux`, `./RomRedux`. Btrfs only (ext4 and xfs have no file compression).
  For system folders `sudo -E ./RomRedux`.
- **Self-test first:** `RomRedux --selftest`. It compresses files it writes itself in your home folder,
  decompresses them, and checks every byte, the dates and the permissions; if it does not print
  `SONUÇ: hepsi tuttu.` ("all checks held"), do not use it on real folders.

Differences: the methods are LZFSE on the Mac and Zstd, Zlib, LZO on Linux. A file is not changed in place; its
compressed form is written beside it, compared byte for byte and swapped in one step (on Linux the kernel
compresses in place). On Linux sizes are approximate (`≈`). `sudo` instead of "Restart as administrator".
Memory: `~/Library/Application Support/RomRedux/` on the Mac, `~/.local/share/RomRedux/` on Linux.
The window and the self-test were run and passed on GitHub's macOS (Apple Silicon, Intel; APFS) and Ubuntu (Btrfs)
machines on 2026-12-14; they have not been used on real user folders yet.

## Quick start

1. On the `Suggestions` tab press `Scan computer` (takes a few minutes, changes no file).
2. `Select all recommended`, then `Add checked to list`.
3. On the `Compress` tab pick a method (LZX frees the most) and press `Compress`.
4. For folders under Program Files, first `Restart as administrator`.
5. The result stays on the `History` tab as a report; `Decompress selected` from there if you want.

## What it does

- **Disk status:** each drive's fill, free and total space; refreshed while a run is going.
- **Compress tab:** add folders or files (drag and drop works too), see their real size and the space they take
  on disk with `Measure`, shrink them with `Compress`, restore them with `Decompress`. A progress bar, elapsed
  and remaining time, the file being worked on and a summary at the end are shown. The `Last compression`
  column shows when each row was last compressed.
- **Suggestions tab:** `Scan computer` looks at big folders on fixed NTFS drives and lists the ones worth
  compressing with an estimated saving. The estimate reads parts of 40 files picked by size from each folder and
  compresses them in memory; no file is changed. Folders with an estimated saving under 200 MB are not shown.
  The `Suggestion` column gives the verdict first; it looks at how much of the folder changed in the last
  14 days, because a file that gets written is decompressed by itself: under 20% `Suitable`, under 50% in yellow
  `Partly` (the changing part gets decompressed), above that in red `Not recommended` (no saving left). Then, if
  any, `when opened as administrator`, `some already compressed`. A folder already on the Compress list does
  not appear in suggestions; it comes back if removed from the list, and once compressed it is not suggested
  until the next scan. Clicking a column header sorts by that column, clicking it again reverses the order;
  the `Suggestion` header gathers suitable ones at the top and not recommended ones at the bottom.
  `Select all recommended` checks every `Suitable` row, `Clear selection` unchecks them; below the list the
  count, size and estimated saving of the checked rows are shown. `Add checked to list` moves them to the
  Compress list with the scan's figures, without measuring again. `Add checked to Protected` moves them to
  Protected: they leave the suggestions and the Compress list, and later scans don't suggest them. The last
  scan's result is remembered.
- **History tab:** total space freed on this computer, the date of the last compression and every run. Each run
  (one press of `Compress` or `Decompress`) is one closed row; opened, it shows its own report: on-disk size
  before and after, file counts, the change in free space, whether it ran as administrator, failed files (by
  target first, file by file when opened, with the reason) and each target. `Decompress selected` decompresses
  the selected target, or all of the run's targets if another row of the run is selected; `Delete record`
  deletes the record and its report the same way. `Clear history` asks, then deletes every record and report;
  the list, Protected and the files stay.
- **Loosened files:** when a game or program updates, the files it writes are written uncompressed again;
  `Measure` then shows "loosened: N files" on the row. `Recompress loosened` on the History tab measures the
  targets RomRedux compressed last, says which have loosened and recompresses them after you confirm (only the
  decompressed files are processed). `Automatically once a week` does the same on Sundays at 12:00 without
  opening a window: Task Scheduler on Windows, a LaunchAgent on the Mac, crontab on Linux; by hand
  `RomRedux --recompress`. While the window is open that run does nothing.
  Records written before reports existed have no names or reasons for failed files; there only the number of
  failed files per target is listed.
- **Protected tab:** folders no run ever enters. `C:\Windows` and `WindowsApps` are fixed.

## Methods

| Method | Saving | Speed |
|---|---|---|
| LZX | most | slowest |
| XPRESS16K | medium | medium |
| XPRESS8K | little | fast |
| XPRESS4K | least | fastest |

## Good to know

- Works only on NTFS drives; network paths are not accepted.
- If a compressed file is written to (by an update, say) Windows decompresses it by itself;
  `Recompress loosened` finds these (see the History tab).
- Types that are already compressed, like images and archives, and files under 4 KB are skipped.
- Video and music files are never touched; uncompressed audio like `.wav` is included in that.
  A `.ts` file over 16 MB counts as video; a smaller one counts as source code (TypeScript) and is processed.
- Files that only live in the cloud (OneDrive files not downloaded, for example) are skipped; reading them would
  download them. Shortcut folders (links) are not entered.
- The scan does not suggest `Windows`, `ProgramData\Microsoft`, `AppData\Local\Temp`, `Packages` and `Microsoft`
  folders; you can add them by hand.
- Files held open by another program are reported as "in use"; the rest is done. Windows locks a file while
  compressing it: no other program can write to it meanwhile, nothing written gets lost.
- If a program is running from inside the selected folders (an open game, say), `Compress` and `Decompress`
  name it and ask before starting; the most space is freed with the program closed.
- For protected folders like Program Files the app has a `Restart as administrator` button.
- `Stop` is safe: every file is either finished or not touched at all.
- `Pause` holds a run after the files already in hand; `Resume` goes on from there. Paused time is not counted.
- `Theme:` at the bottom picks System, Light or Dark; it applies when the app reopens.
- `Decompress` checks there is room on the drive first (space needed + 512 MB); if not, it doesn't start.
- While a run is going the app runs at low priority and leaves two cores free; the computer stays usable.

## Updates

- On launch the app looks once at the latest release on GitHub (`api.github.com/repos/hero-999-dev/RomRedux/releases/latest`).
  If it can't, a grey note appears at the bottom of the window: "Could not reach GitHub" without a connection,
  or when to try again if GitHub's limit for anonymous requests (60 an hour) is used up. `Check for updates`
  does the same check by hand.
- If there is a new version a bar appears at the top: `Update`, `Release notes` (opens the release page), `Later`.
- `Update` asks first, downloads this system's package and checks it against the SHA-256 digest GitHub gives;
  if it doesn't match, no file is touched. Then it puts the files in place, opens the new version and closes
  itself. The list, memory and Protected stay as they are (they live in `RomRedux-Data\` or the system's data folder).
  - Windows: the running exe is renamed `RomRedux.exe.old` and the new one takes its place; the old file is
    deleted on the next launch.
  - macOS: every file in `RomRedux.app` is first written beside it, then replaces the old one in one step.
  - Linux: the same in the `RomRedux` folder.
- If the folder can't be written (Program Files, `/Applications` owned by another user, `/opt`) or it runs from a
  developer build like `app\`, the download page opens instead.
- On launch the app compresses its own exe; an update waits for that to finish, and compresses the new exe
  before putting it in place.
- No update starts while a run is going. This is the only place the app goes online; no data is sent
  (the request carries only a `User-Agent` with the version number).

## Files

```
RomRedux
├─ app\                    the working app
│  ├─ RomRedux.exe         run this (needs the .NET 10 Desktop Runtime)
│  ├─ RomRedux.dll         the app itself
│  └─ RomRedux-Data\       one folder per computer (not in the repository, created on first launch)
│     └─ <computer name>\  memory.json (memory) and reports\ (a report for every run)
├─ src\                    source, C# WinForms
│  ├─ Program.cs           entry: after an update, --recompress, taskbar identity, window
│  ├─ MainForm.cs          window: four tabs, runs, report tree
│  ├─ Engine.cs            engine: measure, compress, decompress, scan the computer
│  ├─ Native.cs            Windows calls (WOF)
│  ├─ Store.cs             memory file, report file, number formats
│  ├─ DiskPanel.cs         disk bars
│  ├─ Update.cs            update from GitHub (shared by Windows, Mac and Linux)
│  ├─ Lang.cs              the window's language: lang\xx.json tables (shared)
│  ├─ Recompress.cs        loosened targets, --recompress and the weekly task (shared)
│  └─ RomRedux.ico         icon, a pixel cube
├─ cross\                  macOS and Linux: Avalonia window, MacNative, LinuxNative, self-test
├─ tests\Test-Engine.ps1   tries the engine and the window in a temporary folder
├─ tools\Make-Icon.ps1     draws the cube and writes src\RomRedux.ico
├─ tools\Scan.ps1          runs the computer scan without a window
├─ tools\package_cross.py  makes the four Mac and Linux packages
├─ lang\                   translation tables: the key is the Turkish text, the value its translation; keys.json has every key
├─ tools\lang_keys.py      pulls the keys out of the code, lists missing and broken ({0}, line breaks) translations
├─ tools\build_web.py      writes the Vercel page (web\index.html) from RomRedux.html
├─ vercel.json             Vercel: runs build_web.py, publishes only web\ (not the .md files)
└─ RomRedux.html, README.md, README.tr.md, PROMPT.md, HANDOVER.md, TEST.md, LOG.md, MAC.md, MAC.tr.md
```

## Memory files

`app\RomRedux-Data\<computer name>\memory.json` (`%LocalAppData%\RomRedux\memory.json` if it can't write next to
the exe). Versions before 0.3.0 wrote the memory straight next to the exe; that file and its reports move into the
folder of the first computer that opens it:

| Field | What it holds |
|---|---|
| `Algorithm` | The chosen method (`Lzx`, `Xpress16K`, `Xpress8K`, `Xpress4K`). |
| `Targets` | The paths on the Compress list. |
| `Excluded` | The paths added to Protected. |
| `History` | One row for every target of every run: time, operation, path, method, before and after (bytes), file counts, duration, whether it was cut short, and the run's name (`Run`). |
| `ScanDate`, `Suggestions` | The date of the last scan and the candidates it found. |
| `Language` | The window's language (`tr`, `en`, …); empty follows the system. |

A memory file that can't be read is not deleted: it is kept as `memory.json.bad` and the app starts with an empty memory.

`app\reports\<run>.txt`, run name `yyyyMMdd-HHmmss-compress` or `-decompress`. Tab-separated, one fact per line:

```
admin   1
free    C:\    <free bytes before>    <free bytes after>
target  <target folder>
fail    <reason>    <file path>
```

Don't edit `memory.json` while the app is open: the app keeps its state in memory and writes over the file.

## Build

Needs the .NET 10 SDK. With the app closed, in the repository folder:

```
dotnet publish src\RomRedux.csproj -c Release -o app
pwsh -File tests\Test-Engine.ps1
```

If the app is open, build into another folder first, run the test against that build, and copy the files into
`app\` once the app is closed:

```
dotnet publish src\RomRedux.csproj -c Release -o $env:TEMP\romredux-stage
pwsh -File tests\Test-Engine.ps1 -Dll $env:TEMP\romredux-stage\RomRedux.dll
```

The release's single-file exe (with .NET inside):

```
dotnet publish src\RomRedux.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o <folder>
```

If the icon changes: `pwsh -File tools\Make-Icon.ps1`, then rebuild; for the Mac and Linux icon
`pwsh -File tools\Make-Icon.ps1 -Preview cross\RomRedux.png`.

## Test

`pwsh -File tests\Test-Engine.ps1` — details in `TEST.md`. It touches only the `%TEMP%\romredux-test` folder and
ends with "All checks passed." On Mac and Linux `RomRedux --selftest`.

## Privacy

Nothing in the repository belongs to this computer: `app\RomRedux-Data\` (formerly `app\memory.json`,
`app\reports\`) and build leftovers (`src\bin`, `src\obj`) are kept out by `.gitignore`. The app goes online only to
look at the latest release on GitHub and, after you confirm, to download the update; it sends no data anywhere.
The only places it writes are its own memory and report files (and, when updating, its own program files).
