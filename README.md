<table>
<tr>
<td width="120"><img src="cross/RomRedux.png" alt="" width="96"></td>
<td><h1>RomRedux</h1><b>Get back gigabytes on your drive by shrinking your games and programs where they are, and keep using them as before.</b></td>
</tr>
</table>

[![downloads](https://img.shields.io/github/downloads/hero-999-dev/RomRedux/total?style=flat-square&label=downloads)](https://github.com/hero-999-dev/RomRedux/releases)
[![stars](https://img.shields.io/github/stars/hero-999-dev/RomRedux?style=flat-square&label=stars)](https://github.com/hero-999-dev/RomRedux/stargazers)
[![release](https://img.shields.io/github/v/release/hero-999-dev/RomRedux?style=flat-square&label=release)](https://github.com/hero-999-dev/RomRedux/releases/latest)
![Windows · macOS · Linux](https://img.shields.io/badge/Windows%20%C2%B7%20macOS%20%C2%B7%20Linux-175ed0?style=flat-square)
[![Support the dev](https://img.shields.io/badge/Support%20the%20dev-ffdd00?style=flat-square&logo=buymeacoffee&logoColor=000000)](https://buymeacoffee.com/hero999)

[**Download the latest release**](https://github.com/hero-999-dev/RomRedux/releases/latest) ·
[Web guide in eight languages](https://hero-999-dev.github.io/RomRedux/) · [Türkçe](README.tr.md)

![Compress tab: six folders with their sizes and the estimated saving of each method](docs/images/compress-en.png)

## What it does

- **Finds the space:** scans your drives and lists the folders worth compressing, with an estimated saving for each.
- **Shows it before you start:** see what each compression method would save. Nothing changes until you press `Compress`.
- **Keeps everything in place:** no archives and nothing to unpack. Games and programs open from the same folder as before.
- **Remembers:** a chart of the space you gained, and **What filled up again?** shows which folders have grown since.
- **Goes back:** `Decompress` returns the files to their normal state whenever you want.

## How much space does it free?

**On a 400 GB drive, RomRedux freed 69.9 GB.** That is 17% of the whole drive, and nothing was deleted.

| Measured on one Windows computer | |
|---|---|
| Size of the drive | 400.7 GB |
| Compressed | 85 folders, 139.4 GB in total |
| **Space freed** | **69.9 GB**, about half of what those folders used |
| Time | 2 h 4 min in total |

It was done in three steps:

| Step | Space freed |
|---|---|
| 1. The first 7 folders | 16.1 GB |
| 2. All 85 folders, including those 7 | 41.6 GB |
| 3. The same folders again, this time as administrator | 12.2 GB |
| **Total** | **69.9 GB** |

Step 3 reached files in `Program Files` that Windows only lets an administrator change.

Your result depends on what is in your folders and will differ. Programs, many games and project files usually shrink well. Videos, pictures and archives are compressed
already, so RomRedux skips them.

## Which files does it compress, and which not?

RomRedux works only in the folders you pick, not on the whole drive. Inside them, files that would not shrink stay as they are.

| ✓ Compresses | Examples |
|---|---|
| Programs | `.exe` `.dll` `.so` |
| Text, log and code files | `.txt` `.log` `.json` `.xml` `.js` `.cs` |
| Uncompressed game and picture files | `.bmp` `.tga` `.dds` `.tif` |

Every other type that is not in the next table is compressed too. Some, such as documents, shrink only a little.

| ✕ Does not compress | Examples |
|---|---|
| Videos | `.mp4` `.mkv` `.avi` `.mov` `.webm` |
| Music and sound | `.mp3` `.flac` `.wav` `.ogg` `.m4a` |
| Photos | `.jpg` `.png` `.gif` `.webp` `.heic` |
| Archives | `.zip` `.rar` `.7z` `.gz` `.zst` |

Also left alone: files of 4 KiB or less, files that are only in the cloud, system folders and everything in Protected.

That is why 139.4 GB of the 400 GB in the example above was processed. The rest was free space, system files, skipped types and folders that were not picked.

## How does it work?

It uses the compression built into your operating system. The files take up less room on the drive, and the
system unpacks them in memory whenever a program reads them. That is why every program can still open them.

1. **Scan** the computer or add folders yourself.
2. **Compare** the estimated savings and pick a method. LZX frees the most space, XPRESS4K is the fastest.
3. **Compress.** You can pause or stop at any time.

When a program or an update rewrites a file, that file goes back to its normal size. RomRedux can tell you
when this happens, and you can compress the folder again.

## Screenshots

| Suggestions | History, dark theme |
|---|---|
| ![Suggestions tab: folders sorted by estimated saving](docs/images/suggestions-en.png) | ![History tab: chart of the total saving and past runs](docs/images/history-en.png) |

The pictures show the Windows version with example folders and numbers.

## Platforms and languages

This source tree is **0.7.10**. The download link serves the latest published release.

Windows uses WOF on NTFS (the same mechanism as `compact /exe`). macOS uses APFS on
Apple Silicon and Intel. Linux uses Btrfs on x64 and ARM64. See
[macOS and Linux](#macos-and-linux) for file protection details and setup.

The window speaks eight languages: Türkçe, English, Deutsch, Français, Italiano, Español, Polski, Português. On
first launch it picks the system language (English if that one is not in the list); the `Language` box at the
`Settings` tab changes it and remembers the choice. Report files are written in Turkish in every language.

## Documents

| File | What is in it |
|---|---|
| `README.md` | This file: install, use, rules, files, build. `README.tr.md` is the Turkish copy. |
| [RomRedux-Guide.html](RomRedux-Guide.html) | The page behind the [web guide](https://hero-999-dev.github.io/RomRedux/). Download and open this standalone eight-language user guide for setup, interactive examples and troubleshooting. |
| `RomRedux.html` | The project explained visually: mind maps, flows, a sketch of the window. Opens in a browser with a double click, needs no internet. (Turkish) |

## Install (on another computer)

Needs: 64-bit Windows 10 or 11 and an NTFS drive. Both downloads of the GitHub release carry .NET 10 with them:

- **`RomRedux-Setup.exe`** installs RomRedux for your account, without administrator rights. It adds RomRedux to the Start menu
  and to Windows' list of installed apps, where you can remove it again. It asks whether you
  want a desktop shortcut.
- **`RomRedux-Windows.zip`** needs no installation: unzip it into a folder you can write to and run `RomRedux.exe`.

Both update themselves from inside the app. After an update, a copy from the ZIP asks once whether it should become the
installed one. If you agree, the program moves with its lists, history and reports, and the old copy is deleted; your own files
stay. **Settings → Install on this computer** does the same later. A copy on an external drive stays as it is.

The repository's own `app\` needs the .NET 10 Desktop Runtime:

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
- A short tour opens by itself on the first launch.
- To remove it, use `Remove RomRedux` in `Settings`, Windows' list of installed apps if you used the setup, or `Uninstall RomRedux.cmd` beside the exe on Windows and
  `./uninstall.sh` on Linux. It asks first, then deletes the program, settings, history, reports, automatic repeat,
  background start and shortcuts. Your own files in the folder are left alone. Compressed files stay compressed and open
  without RomRedux; `Decompress` them first if you want them back as they were.
- Every computer gets its own memory: a `RomRedux-Data\<computer name>\` folder next to the exe is created on
  first launch and never goes into the repository. If the same copy (on a USB stick, say) is opened on several
  computers, each uses its own folder; lists, histories and reports don't mix.
- Neither the setup nor the exe is signed. Windows may say "Windows protected your PC" on first
  launch (`More info > Run anyway`); a security program that watches behaviour may also stop it.
- The repository's `app\` is built from the same version as the source; you can build it yourself too
  (`Build` below).

## macOS and Linux

Build the packages on Windows with `python tools/package_cross.py <folder>`. The build needs the
.NET 10 SDK and the [pinned ad hoc signing tool](#preparing-the-release-archives).

| Package | Runs on |
|---|---|
| `RomRedux-macOS-AppleSilicon-App.tar.gz` | M1 and later Macs |
| `RomRedux-macOS-Intel-App.tar.gz` | Intel Macs |
| `RomRedux-Linux-x64.tar.gz` | Ordinary Linux computers |
| `RomRedux-Linux-arm64.tar.gz` | ARM Linux (Raspberry Pi 4/5 64-bit, ARM laptops) |

In every package `README.txt` (English) and `OKU-BENI.txt` (Turkish) walk through the install. In short:

- **Mac (APFS).** Move `RomRedux.app` to Applications. The package uses a free ad hoc
  signature for bundle integrity. It has no Developer ID or notarization. macOS may still block
  the first launch. Verify your download against `SHA256SUMS.txt` on the official release page.
  Read [Apple’s guidance](https://support.apple.com/en-us/102445) if macOS warns you.
  Do not open anything flagged as damaged or malicious.
- **Moving from 0.6.1 on Mac.** Choose **Check for updates** and open the
  official GitHub release when prompted. Pick the `-App.tar.gz` for your Mac. Finish any work,
  quit RomRedux and move the old app to a separate folder in Finder. Install the entire new app
  without merging folders. Keep the old copy until the new one works. Leave
  `~/Library/Application Support/RomRedux` in place. Starting with 0.6.2, use the app
  for subsequent GitHub updates.
- **Linux:** `tar xzf …`, `cd RomRedux`, `./RomRedux`. Btrfs only (ext4 and xfs have no file compression).
  For system folders `sudo -E ./RomRedux`.
- **Self-test first:** `RomRedux --selftest`. It compresses files it writes itself in your home folder,
  decompresses them, and checks every byte, the dates and the permissions; if it does not print
  `SONUÇ: hepsi tuttu.` ("all checks held"), do not use it on real folders.

Differences: the methods are LZFSE, ZLIB and LZVN on the Mac and Zstd (levels 1–15 on Linux 6.15 and later), Zlib, LZO on Linux. A file is not changed in place; its
compressed form is written beside it, compared byte for byte and swapped in one step (on Linux the kernel
compresses in place). On Linux sizes are approximate (`≈`). `sudo` instead of "Open as administrator".
Memory: `~/Library/Application Support/RomRedux/` on the Mac, `~/.local/share/RomRedux/` on Linux.
On 2026-12-19, the window and self-test checks passed on Apple Silicon and Intel Mac VMs (APFS)
and on Ubuntu x64 and ARM64 (Btrfs) using generated samples. The Intel Mac first reported
a file in use; the retry and recovery tests then passed on both systems.
On 2026-12-24 the 0.6.3 code, including all three Mac methods, passed on both Mac types and on Linux x64 and ARM64.
On 2027-01-02 the published 0.7.10 packages passed the self-test on the same four systems, and removing RomRedux
left nothing of its own behind there.

## Quick start

1. Choose `Add folder` or `Add file`, or drag folders and files into the middle of the window.
2. Check the boxes for the items to process. The action buttons show the checked count, total size
   and estimated saving alongside them. Clicking a row highlights it for removal from the list.
   Items that are no longer on the computer are dimmed, say `Not found` and are not counted. They come back with their drive;
   `Remove missing` takes them out of the list.
3. The methods stand side by side above the buttons, each with its estimated size and saving for the checked items.
   None is marked at launch: pick one and press `Compress` to start. With two or more targets RomRedux asks first, showing their total
   size and estimated saving, or saying that not all of them are measured. For folders under Program Files
   on Windows, you can first use `Open as administrator: for protected folders` next to `Remove from list`.
4. Review the report in `History`. Right-click a record there and choose `Decompress selected` to undo the operation if needed.

For help finding folders to compress, choose `Scan computer` in `Suggestions`, check the folders
you want and press `Add checked to list`.

### Selection summary

Adding a folder or file starts a read-only measurement. On later launches, the list opens with any
available previous measurements, marked with their dates. Choose `Measure` to check for changes.
Enable `Measure on startup` on the **Settings** tab to check saved local targets automatically. The setting is
off by default. You can stop a measurement at any time. While it runs, the method and the settings can still be changed.

RomRedux keeps up to 512 aggregate readings for seven days in the local profile. A new measurement
checks the current protection rules and file metadata before reusing a matching estimate. Changes
trigger new sampling. Compression, decompression and automatic runs always inspect the files again.
The cache stores no sample contents or individual file list.


Total size is the logical size of the files, excluding protected folders. If you check both a parent
and its child, their contents are counted and processed once. Add a child folder to `Protected`
to exclude it from a parent operation.

`On disk` is the space the checked files really take. The line below it splits the whole drive into
checked, protected, other and free; checked files are counted there by their space on the disk.

The estimate covers additional savings. RomRedux reads up to 40 eligible files per target, 256 KiB
at a time. Large files are picked more often, and each sampled file counts in proportion to the
bytes it stands for, so many small files cannot outweigh one large file or the other way round.
A file that holds a large share of the target is read in up to 16 places. It evaluates the
available methods on the same samples in memory. Change the
method to refresh the selection total and the estimates in Suggestions. You can do this without
rereading the samples. If a previous scan lacks figures for the selected method, scan again or
use **Measure** on your selection. Incomplete selections never show a partial gain.

On Windows the XPRESS estimates use 4, 8 and 16 KiB windows. LZX uses a 32 KiB approximation.
Mac previews use LZFSE, ZLIB and LZVN. Linux previews use Zstd, Zlib and LZO, with approximations if the
optional Zstd or LZO libraries are missing. File contents, block allocation and filesystem
overhead can all affect actual savings. Two methods can give the same estimate.

## What it does

- **Disk status:** each drive's fill, free and total space; refreshed while a run is going.
- **Compress tab:** add folders or files (drag and drop works too), see their real size and the space they take
  on disk with `Measure`, shrink them with `Compress`, restore them with `Decompress`. A progress bar, elapsed
  and remaining time, the file being worked on and a summary at the end are shown. The `Last compression`
  column shows when each row was last compressed. On Windows, drag the dividers between
  headers to resize columns. The right edge stays fixed in both the Compress and Suggestions
  tables. Changing the window width fits the columns to the available space again.
- **Suggestions tab:** `Scan computer` looks at big folders and lists the ones worth
  compressing with an estimated saving. On Windows, tick the drives to scan at the top of the window; the choice is
  remembered. NTFS drives start ticked, external ones too; a drive you plug in appears within seconds. A drive that is not NTFS cannot be ticked and says why.
  After the scan the page names the drives it looked at, with the number of suggestions on each. Sampling gives more weight to larger files and leaves files unchanged.
  Folders qualify if any available method is estimated to save at least 200 MiB. A method with
  no expected savings will not be selected by **Select all recommended**.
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
- **Progress** shows the current path, files, bytes, speed and elapsed time. The estimated time left
  appears when there is enough progress to calculate it. Pausing stops the work clock.
- **Savings chart** in History shows cumulative savings or the change of each operation, one bar per operation. Choose the last 7, 30
  or 90 days or all available history. Hover or use the arrow keys to inspect a point. `Home` and `End`
  select the first and last points. Restoring files reduces net savings. The chart uses the remaining
  records, so deleting a record changes it. Live free space is shown above the tabs.
- **History** shows net savings recorded by past runs, the date of the last compression and every run. Each run
  (one press of `Compress` or `Decompress`) is one closed row; opened, it shows its own report: on-disk size
  before and after, file counts, the change in free space, whether it ran as administrator, failed files (by
  target first, file by file when opened, with the reason) and each target. `Decompress selected`, on the right-click menu, decompresses
  the selected target, or all targets if another row of the run is selected. `Delete record` removes the
  selected entry. `Clear history` asks for confirmation before removing all entries. RomRedux deletes a report
  only when its last entry is removed and the folder, file identity and content digest match. It leaves
  personal notes, edited files and unverifiable reports from earlier versions in place.
  Very old records show only a failure count for each target.
- **History → What filled up again?** tells whether the space you saved is still there. It says how much came back
  since the last completed compression, less what folders that shrank gave back, and lists the folders that have grown, largest first.
  It only looks; **Recompress** in the same window measures again and asks before it writes anything.
  The answer is kept and opens at once the next time, with its date. **Check changed folders** then looks only at the
  folders that changed since, **Scan everything again** at the whole list.
  **Details** shows every comparison and has a search box that filters the report in memory.
  Progress, **Stop** and the short answer stay in the History tab.
  It reads file metadata with the existing exclusions, counts nested targets once and never rescans a drive.
  When the baseline allows it, Details lists file sizes, disk usage and the change in savings separately.
  If a folder grows by 2 MiB in file sizes and 3 MiB on disk, the difference is a 1 MiB fall in savings.
  Btrfs shows logical sizes and counts. A file can contain both compressed and uncompressed blocks
  after an edit and still count as compressed. For a closer look at Btrfs extents, see
  [compsize](https://github.com/kilobyte/compsize). Older records lack some measurements.
  A changed protection scope or a replaced directory can invalidate a comparison.
- **Settings → Run in the background** is off by default. With it on, RomRedux starts without a window when you
  sign in, and stays as an icon beside the clock when you close the window with X. It follows the same rules as an open window, tells you when it finds
  something and never compresses by itself. **Open RomRedux** in its menu shows the window, **Quit** ends it.
  It runs without administrator rights. Some Linux desktops do not show such an icon; the notice still comes
  where `notify-send` exists.
  Up to 0.7.5 these were two settings; if either was on, the new one is on.
- **Settings → Add to the right-click menu** (Windows) puts **Compress with RomRedux** in the menu of folders in
  File Explorer. RomRedux asks once on first start. On Windows 11 the entry is under **Show more options**.
  RomRedux measures the folder and tells you if it is already compressed, how much of it is not compressed now,
  or what compressing would free. It never compresses without asking. Folders you send while it is working wait their
  turn and are answered one by one. Removing RomRedux removes the entry too.
- **Settings → Suggest when idle** is on by default. While RomRedux is open, 30 minutes without
  input trigger a metadata check of previously compressed local folders still on your list.
  Activity stops the automatic check. If the desktop cannot report idle time, the check waits.
  This option never starts compression or enables the automatic repeat.
  On Windows and macOS an offer requires a measured drop in savings and at least one eligible candidate.
  Btrfs compares counts instead: fewer compressed files and more plain files.
  Before offering, RomRedux reads samples of the plain files in that folder and estimates what compressing again
  would save. If that is next to nothing, for example because videos took the place of the old files, nothing is offered.
  The limit is the one the right-click menu uses: 1% of the folder, at least 1 MB and at most 100 MB.
  If the files cannot be read because they are in use, nothing is offered either; a later check looks again.
  Adding files alone or deleting files alone does not trigger an offer. Several changes can
  produce the same pattern, so a suggestion cannot identify the cause of the loss. For older
  records, the first complete reading can provide a local baseline for future comparisons.
  Choose **Review**, check the folders you want and confirm with **Recompress**.
  Newly added files in those folders may also qualify. The amount recovered can differ from
  the estimate. **Remind me later** pauses suggestions for six hours, also after RomRedux was closed.
  The icon beside the clock only opens the window; the offer waits there as a line. On Windows a click on the notice opens
  **What filled up again?** with the kept answer, without a new scan. **Recompress** there asks which folders you want and reads only those.
- **Settings → Watch folders** (Windows) is off by default. Windows then tells RomRedux when a folder you compressed
  changes, for example after a game update. Once the folder has been quiet for ten minutes and the computer idle for
  five, only that folder is checked, and you get a notice if compressing it again is worthwhile. Turning it on also turns on
  **Run in the background**, and turning that off turns watching off too. It never compresses by itself and does not watch external drives, so that they can be ejected. In a local
  measurement the background copy used about 4 MB of private memory while watching 20 folders.
  After you turn it on, the background copy looks at every compressed folder once, one at a time and with low priority, so
  **What filled up again?** has an answer without a scan by hand. After every sign-in it looks at them again, because changes made
  while RomRedux was not running go unnoticed. It waits while a RomRedux window is open and goes on where it stopped. The History
  tab shows how far it is and how many folders changed since.
- Recompression is offered by the idle suggestion and done by the automatic repeat. To start it yourself, use **Compress**.
  The candidate total includes new files and previous skips. Use **Measure** for an estimate of potential savings.
  **Settings** holds the automatic repeat: off (the default), once a week on Sunday at noon, or
  every day at noon. It runs through Task Scheduler on Windows, a LaunchAgent on macOS or crontab on Linux. For a manual run use `RomRedux --recompress`.
  The worker leaves the profile alone while the main window is open. It exits with 0 when every
  file was handled, 2 when the run was saved but a file could not be processed, and 1 when
  nothing could be done or saved. A file that another program had open, or that changed during
  the run, is taken again by the next run: the target stays registered and the earlier reading
  stays the baseline for space-loss history and idle suggestions. A refusal for any other reason
  still suspends repeat runs until you compress the target yourself. A file that did not get
  smaller is remembered without its name and left out of later repeat runs until it changes or
  another method is chosen. Compressing by hand always tries every file.
  Only a direct compression on the **Compress** tab registers a target for repeat runs. Earlier
  records without an identity and replacement files or folders at the same path are skipped.
  Restoring a child also suspends repeat runs for its parent. To include a target again,
  select it explicitly on the **Compress** tab and compress it. Measuring it does not opt it in.
  Restored files and folders are also skipped when they move to another target and their
  identity can still be verified. Removing a history entry may retain its object ID without
  a name or path so an earlier permission cannot include that content. Clearing all history
  removes these IDs and repeat permissions. Keep permanent exclusions in **Protected**.
  On Linux a failed or ambiguous crontab read cancels the edit. Only this installation's
  exact entry is managed.
- **Protected tab:** folders no run ever enters. `C:\Windows` and `WindowsApps` are fixed.
  The space each takes on the disk is shown beside it; the figures arrive while the tab is open. `≥` means some of
  the folder could not be read, `–` that there is nothing to measure. Only names and sizes are read.
  RomRedux remembers paths and available file system identities. A protected folder renamed on the
  same volume stays protected, as does a new folder at the old path. Alternate drive letters, Linux
  bind mounts and equivalent spellings of the same APFS name are checked too.

## Methods

| Method | Saving | Speed |
|---|---|---|
| LZX | most | slowest |
| XPRESS16K | medium | medium |
| XPRESS8K | little | fast |
| XPRESS4K | least | fastest |

## Good to know

- Works only on NTFS drives (a drive in another format says so at the top of the window); network paths are not accepted.
- A read-only search gets the original bytes [through WOF](https://learn.microsoft.com/en-us/windows/win32/api/wofapi/nf-wofapi-wofsetfiledatalocation).
  In our NTFS tests, opening a file with write access could remove its compression even with unchanged
  content and modification time. A search tool may also store its own index or cache. Drive totals
  include other folders and the Recycle Bin. Dates and sizes alone cannot identify the app responsible.
- Compression skips common image and archive formats and files of 4 KiB or less.
- Both compression and decompression skip known audio and video extensions, including `.wav`, `.midi`
  and `.mxf`. The rule uses the filename. A `.ts` file counts as video above 16 MiB. Add the entire
  folder to Protected to cover other formats.
- Files that only live in the cloud (OneDrive files not downloaded, for example) are skipped; reading them would
  download them. Shortcut folders (links) are not entered. Hidden or read-only Windows files can
  still be compressed. Add their folder to Protected to exclude it from processing.
- The `Windows` folder is never processed, even when you add it by hand. The scan does not suggest `ProgramData\Microsoft`, `AppData\Local\Temp`, `Packages` and `Microsoft`
  folders; you can add those by hand.
- On Windows, Linux and macOS, if RomRedux detects a busy file during compression or decompression,
  it checks again after successive delays of 100, 200, 400 and 800 ms. The delays add up to at most
  1.5 seconds per file. RomRedux proceeds only if the file is free, unchanged and still the same file.
  It reports a persistent lock as “in use” and continues with the other files. `Stop` interrupts
  the wait. Permission failures are never retried.
- If a program is running from inside the selected folders (an open game, say), `Compress` and `Decompress`
  name it and ask before starting; the most space is freed with the program closed.
- On Windows, if a selected folder holds a game that uses DirectStorage (`dstorage.dll`), `Compress` names the folder
  and asks before starting. Such a game may load more slowly once compressed, so it is better left out.
- For protected folders like Program Files the app has a `Open as administrator: for protected folders` button next to `Remove from list`.
- `Stop` is safe: every file is either finished or not touched at all.
- `Pause` holds a run, a measurement too, after the files already in hand; `Resume` goes on from there. Paused time is not counted.
- On Windows, `Settings` shows how much Windows lists as removable. `Clean up in Windows` opens the cleanup page of Windows,
  where you choose what is deleted. Your Downloads folder is part of that amount and of the list. RomRedux deletes none of these files.
- `Guide` in `Settings` explains the whole app, topic by topic. `Start tour` beside it, and
  `Step-by-step guide` on the first screen, show where to click, one step at a time.
- In `Settings`, `Theme:` picks System, Light or Dark, `Language:` one of eight languages. Both apply at once; the app does not restart.
- Selected drives appear first. Scroll the drive list for the others. Hover over a shortened
  path or status to see its full text.
- If a queued file changes, RomRedux skips it. Measure the folder again before starting a new run.
- A protected folder stays excluded even when selected through a link higher up the path. The
  same checks apply to previews, manual actions and weekly runs. Nested targets count once.
- `Decompress` checks each drive before making changes and reserves 512 MiB. On macOS and Linux
  the estimate includes the full temporary copies that may coexist with the originals. If two
  copies have conflicting edits, both are kept and the window reports their locations.
- While a run is going the app runs at low priority and leaves two cores free; the computer stays usable.
- **Licences:** RomRedux itself is under the [MIT licence](LICENSE). The `Licenses` button in `Settings` shows it with the licence texts of the components
  each package carries: .NET on every system, and Avalonia, SkiaSharp, HarfBuzzSharp, MicroCom, Tmds.DBus
  and the Inter font on macOS and Linux. The texts are inside the program file, so no copy is without them.

## Updates

- The version stands at the end of `Settings`. The app checks the [official GitHub releases](https://github.com/hero-999-dev/RomRedux/releases/latest)
  of this repository at startup and when you click `Check for updates`. If GitHub cannot
  be reached or limits requests, a note appears under the button in `Settings`.
- `Update` asks for confirmation, saves your settings, downloads the matching package and checks
  the release, file size and GitHub SHA-256 digest. A failed check blocks installation. The app
  sends no target paths, history or protected list with its requests.
- Starting with 0.6.2, Windows replaces the executable with a backup. Linux and macOS exchange
  complete, verified installation folders. The previous version stays available until the new
  window confirms its version. A failed launch triggers a rollback. After an interruption,
  the next successful launch verifies both copies before cleaning up.
- A read-only folder, a development build such as `app\`, or unexpected files in a Linux or Mac
  installation can prevent replacement. The app offers the GitHub download page. Keep your
  `RomRedux-Data` folder and personal files when moving a portable copy.
- Windows packages have no publisher signature. macOS packages have no Developer ID signature.
  The SHA-256 value allows you to compare the archive with the file on the release page.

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
│  ├─ SelectionPreview.cs  total size and estimated saving for the checked rows
│  ├─ Native.cs            Windows calls (WOF)
│  ├─ Store.cs             history, report verification, number formats
│  ├─ Profile.cs           profile locking, saving and protection copy
│  ├─ Protection.cs        path and file system identities
│  ├─ DiskPanel.cs         disk bars and the choice of drives to scan
│  ├─ FolderWatch.cs       notices changes in compressed folders (Windows)
│  ├─ Update.cs            update from GitHub (shared by Windows, Mac and Linux)
│  ├─ Lang.cs              the window's language: lang\xx.json tables (shared)
│  ├─ SpaceReview.cs       compare protected measurements with recent history (shared)
│  ├─ ReviewStore.cs       the kept answer and what watching noticed (shared)
│  ├─ IdleSavings.cs       idle checks, suggestions and approval validation (shared)
│  ├─ SessionIdle.cs       OS time since last input
│  ├─ Recompress.cs        eligible targets, --recompress and the weekly task (shared)
│  └─ RomRedux.ico         icon, a pixel cube
├─ cross\                  macOS and Linux: Avalonia window, MacNative, LinuxNative, self-test
├─ tests\Test-Engine.ps1   tries the engine and the window in a temporary folder
├─ tools\notices.py        writes the licence texts built into each program (NOTICES.txt)
├─ tools\winget.py         writes and checks the winget manifests of a published version
├─ tools\Make-Icon.ps1     draws the cube and writes src\RomRedux.ico
├─ tools\Scan.ps1          runs the computer scan without a window
├─ tools\package_cross.py  makes the four Mac and Linux packages
├─ lang\                   translation tables: the key is the Turkish text, the value its translation; keys.json has every key
├─ tools\lang_keys.py      pulls the keys out of the code, lists missing and broken ({0}, line breaks) translations
├─ tools\build_web.py      validates RomRedux-Guide.html and writes only web\index.html
├─ .github\workflows\pages.yml  GitHub Pages: runs build_web.py, publishes only web\
├─ vercel.json             the same build for Vercel
└─ RomRedux-Guide.html, RomRedux.html, README.md, README.tr.md
```

## Memory files

`app\RomRedux-Data\<computer name>\memory.json` (`%LocalAppData%\RomRedux\memory.json` if it can't write next to
the exe). Versions before 0.3.0 wrote the memory straight next to the exe; that file and its reports move into the
folder of the first computer that opens it:

| Field | What it holds |
|---|---|
| `Algorithm` | The method picked last, used for Suggestions and automatic repeats; the window marks none at launch (`Lzx`, `Xpress16K`, `Xpress8K`, `Xpress4K`). |
| `Targets` | The paths on the Compress list. |
| `Excluded` | The paths added to Protected. |
| `ProtectionFormat`, `ReportProofs` | Profile format and identity records with SHA-256 digests for new reports. |
| `History` | One row for every target of every run: time, operation, path, method, before and after (bytes), file counts, duration, whether it was cut short, and the run's name (`Run`). |
| `History[].LogicalBytes`, `PackedFiles`, `Scope` | Optional totals and a fingerprint of the target and exclusions for comparison. No per-file list is stored for this feature. |
| `ScanDate`, `Suggestions` | The date of the last scan and the candidates it found. |
| `ScanDisks`, `WatchFolders` | The drives chosen for the scan and whether compressed folders are watched. |
| `SuggestWhenIdle`, `Measurements.Idle` | Idle preference and aggregate baselines for old records. No child names or contents are stored here. |
| `Language` | The window's language (`tr`, `en`, …); empty follows the system. |

`memory.json.protection.json` keeps a separate copy of the protected paths and folder identities.
`review.json` keeps the last answer of **What filled up again?** `watching.json` what watching noticed
and `offers.json` the waiting suggestions; all three can be
deleted, the next check writes them again.
`memory.json.lock` coordinates sessions and flags unfinished changes. To make a backup, close
RomRedux and copy the entire profile folder together.

- If a save fails, use **Try again** and check the result before closing. A read-only disk can prevent
  a new protection from persisting after you close the window.
- If another window changed the profile, reopen this window to pick up the latest settings.
- RomRedux retains damaged settings in a `.bad` file without replacing an earlier copy. It recovers
  available exclusions and stops operations including the weekly task. Review the Protected list,
  add any missing folders and select **Confirm list**. Keep your own backup for targets and history.

The profile folder contains `reports\<run>.txt`. Run names start with `yyyyMMdd-HHmmss-compress`
or `yyyyMMdd-HHmmss-decompress`. Fields are separated by tabs.

```
admin   1
free    C:\    <free bytes before>    <free bytes after>
target  <target folder>
fail    <reason>    <file path>
```

When RomRedux detects a concurrent change, the older window stops processing files and saving settings.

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

Use `python tools/test_local.py` on Windows with NTFS, Python 3.12+, PowerShell 7 and .NET 10 SDK.
Add `--archive path/to/RomRedux-Windows.zip` to test the packaged worker and updater.
The runner creates isolated fixtures and removes its own temporary directory. On Mac and Linux run
`RomRedux --selftest`.

## Preparing the release archives

From a clean source tree on Windows with .NET 10, Python 3.11+ and PowerShell 7, run
`python tools/package_release.py <empty-output-folder>`. The version in the Windows and
cross-platform projects must match. This produces the Windows setup, five packages and `SHA256SUMS.txt` locally.
The setup (`setup/RomRedux.nsi`) needs NSIS 3: put `makensis` on the PATH or set `ROMREDUX_MAKENSIS` to it.
The Windows archive keeps `RomRedux/RomRedux.exe` for the 0.6.1 updater. Mac and Linux archives
include a versioned `RomRedux.files.json` inventory. Only the two Mac bundles are ad hoc signed.
Use the official apple-codesign 0.29.0 Windows x64 binary and set `ROMREDUX_RCODESIGN` to its path.
No certificate, Apple account, upload or publishing step is involved.

## Privacy

The app keeps its settings, targets, reports and recovery journal on the computer. Mac and Linux
can also create a temporary copy beside the selected file. If a recovery cannot safely choose one
copy, both files remain available. Release checks and downloads contact GitHub. They send the app
version in the HTTP user agent and never include the target list, file contents or history.
