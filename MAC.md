# MAC — the macOS and Linux version

How macOS file compression works, where a file could get damaged and what RomRedux does about it; Linux (Btrfs)
at the end. Sources: `decmpfs.h` in Apple's open-source kernel, the source code of the `afsctool` tool, the
`getattrlist(2)` man page, the .NET 10 support list.

Türkçe: [MAC.tr.md](MAC.tr.md)

## 1. How transparent compression works on macOS

The counterpart of Windows' WOF is **decmpfs** on APFS. Apple already compresses system files this way; the format
has been the same for years. The difference from Windows: **there is no system call that does the compressing.**
The app writes the compressed form of the file itself; the kernel only decompresses it when reading.

A compressed file looks like this:

| Part | Content |
|---|---|
| Data fork | Empty (0 bytes) |
| `com.apple.decmpfs` extended attribute | 16-byte header: `cmpf` magic (0x636d7066), compression type, original size (64-bit). All little-endian |
| `com.apple.ResourceFork` extended attribute | The compressed data: 64 KB chunks, an offset table at the start |
| File flag | `UF_COMPRESSED` (0x20) |

Types: zlib 3/4, LZVN 7/8, **LZFSE 11/12** (odd: data inside the header, even: in the resource fork).
RomRedux uses **LZFSE** (the closest ratio to Windows' LZX, available since macOS 10.11).

The LZFSE resource fork: for `n` chunks, `n+1` 32-bit offsets; the first is `(n+1)*4` (right after the table), the
last is the end of the data. Each chunk is the LZFSE output of a 64 KB block. Files with a single chunk whose
compressed form is no more than 3786 bytes are written without a resource fork, straight after the header (type 11).

Limits: a file over 2 GB can't be compressed in this format; a file that doesn't get smaller is left alone.

## 2. Where a file could get damaged — and the safeguard

`afsctool` changes the file in place: it first deletes the data, then writes the compressed form. If something
goes wrong in between, the only copy of the file is in memory; checking it by reading back is optional too.
RomRedux doesn't do that.

**RomRedux's way (for every file):**

1. The file's identity, size and modification date are noted; the file is read.
2. A hidden temporary file is opened in the same folder and the compressed form is written **to it**. The original
   file is not touched.
3. The temporary file is read back, opened by the kernel itself, and compared **byte for byte** with the original.
   On a single byte of difference the temporary file is deleted, the original stays as it is, and the report says
   "could not be verified". Any mistake of mine in the format is caught here.
4. Owner, permissions, ACL, every extended attribute (quarantine, tags, signature info) and dates are copied to
   the temporary file.
5. The original's size, modification date and status-change date (ctime: it also changes when permissions, owner
   or extended attributes change) are checked again; if any changed, the work is dropped.
   From this moment RomRedux never opens either file again; the kernel's notification (`kqueue`, with an
   event-only handle) reports anything written to either file, and such a report is always another program's.
   It also checks whether any program holds the file open (`proc_listpidspath`).
6. The two files swap **in one step** (`renamex_np`, `RENAME_SWAP`). If the power goes, there is either the old
   or the new file, never half a file.
7. After the swap: if the old file was written to, its size or date changed, or a program still holds it open,
   it is swapped back and the file is skipped as "in use". If the new file is also in a program's hands, neither is
   given up: the original is kept beside it and the report says so; the unfinished-work record puts it back once no
   program holds it. If none of this happened, the old file is deleted.

Every temporary file is written to an unfinished-work record before it is created. On launch and after every run
this record is read: a copy a program still holds open is not touched and waits for the next launch; temporary files
left by an earlier crash are deleted; if the original was written to just before the swap, the newer copy is put
back under its name. The window says what was done.

**Decompressing** works the same way: the file is read decompressed from the kernel, written to a plain temporary
file, compared and swapped.

**Writing to a compressed file later is safe:** macOS decompresses the file itself before writing (like Windows).

## 3. Files never touched

| Case | Why |
|---|---|
| Hard-linked files | The swap would break the link and leave two separate copies |
| **APFS clones** (files duplicated in Finder that share blocks) | Rewriting a clone **takes** space. The "private size" is read with `getattrlist`; if the file's blocks are shared it is skipped |
| Files that live in iCloud (`SF_DATALESS`), `~/Library/Mobile Documents`, `~/Library/CloudStorage` | Reading would download the file |
| Already compressed (`UF_COMPRESSED`) | Nothing to do |
| Locked (`uchg`), immutable-flagged files | The user locked them |
| Old Mac files with their own resource fork | It would be overwritten |
| Files owned by another user (when not administrator) | Ownership could not be given back |
| Files over 2 GB or under 4 KB | Format limit / no saving |
| Video, music, images, archives | The same list as on Windows |
| `/System`, `/Library/Apple`, `/private/var/vm`, `/Volumes`, `.Trashes`, `.Spotlight-V100`, `.fseventsd`, Time Machine backups | The system's or other disks' |

## 4. macOS specifics

- **The system disk is read-only:** since macOS 11 `/System` is sealed; it can't be written anyway. User data is on
  `/System/Volumes/Data`, and `/Applications` and `/Users` are mounted from there. The scan starts from
  `/Applications`, `/Users`, `/Library`, `/opt` (Homebrew) and `/usr/local`; `/System/Volumes/Data` is not walked
  separately (so the same files aren't counted twice).
- **Privacy permissions (TCC):** folders like `Mail`, `Messages` and `Safari` can't be read without "Full Disk
  Access"; an unreadable file is skipped and shows up in the report. Changing programs in `/Applications` needs the
  **"App Management"** permission since macOS 13; without it those files are "access denied". Permissions are tied
  to the signature: unsigned (ad-hoc), the permission may be asked again on every new version.
- **App Store apps** are owned by `root`; they are compressed only when running as administrator (like Program
  Files on Windows).
- **App signatures don't break:** a signature looks at the file's content, and the content stays the same.
  Changing a running program's file is safe too; the running copy keeps using the old file.
- **Freed space may not show at once:** Time Machine's local snapshots hold the old blocks. The space frees up when
  the snapshots are deleted (macOS deletes them itself; by hand `tmutil`). The report says so.
- **Time Machine backs up** the compressed files again on the next backup (they count as new); the first backup may
  take long.
- **Spotlight** re-indexes changed files; CPU use goes up for a short while after a run.
- **On-disk size:** `getattrlist` returns allocated size, flags, link count and private size in one call. (`stat`
  has a different symbol name on Intel and Apple Silicon; `getattrlist` doesn't have that problem.)
- **Compression library:** macOS's own `libcompression` (`COMPRESSION_LZFSE`), nothing to install.
- **Estimate:** 32 KB chunks on Windows, 64 KB on macOS; the scan estimate is calculated accordingly.
- **Administrator:** there is no "Restart as administrator" button like on Windows; an app started with `sudo` says
  in the window that it is administrator. It keeps the list and the history of the user who ran `sudo` (one memory
  for both), and gives the files it writes there back to that user.

## 5. Version and packaging

- Built with **.NET 10** (long-term support) and bundled into the app; nothing extra is installed on the Mac.
  Microsoft's .NET 10 list has macOS **15, 26, 27** (arm64 and x64); support for 14 ended on 2026-09-14. The files
  in the package need at least macOS 12; they may open on 12–14 but were not tried there.
- **Interface:** Avalonia 12, built in code (no XAML); the four tabs and texts are the same as on Windows.
- **Two packages:** `RomRedux-macOS-AppleSilicon.tar.gz` (arm64) and `RomRedux-macOS-Intel.tar.gz` (x64);
  inside, `RomRedux.app`, `README.txt` (English) and `OKU-BENI.txt` (Turkish). A zip made on Windows forgets which
  files are executable; tar doesn't. `python tools/package_cross.py <folder>` makes all four packages (Linux
  included) at once.
- **Signature:** .NET's launcher comes ad-hoc signed; the package as a whole is not signed, there is no Apple
  developer account. macOS may therefore say the app "is damaged and can't be opened". Before the first launch, in
  Terminal:
  `xattr -dr com.apple.quarantine /Applications/RomRedux.app` and
  `codesign --force --deep -s - /Applications/RomRedux.app`.
- **Memory file:** `~/Library/Application Support/RomRedux/memory.json` (writing inside the package would break the
  signature); reports in `reports/` beside it, the unfinished-work record `pending.txt`.

## 6. Project layout

| Path | Content |
|---|---|
| `src\Update.cs` | Updates; on the Mac the `RomRedux.app`, on Linux the folder holding `romredux.desktop`, is updated in place and reopened with `open -n` / directly |
| `src\Lang.cs`, `lang\*.json`, `src\Recompress.cs` | The window's language and loosened targets; **shared**. The weekly task is `~/Library/LaunchAgents/io.github.hero-999-dev.romredux.recompress.plist` on the Mac and a crontab line (`# RomRedux recompress`) on Linux |
| `src\Engine.cs`, `src\Store.cs` | Engine and memory; **shared** with the Windows app, linked into the `cross` project (no copy) |
| `src\Native.cs` | Windows (WOF); the Windows app's behaviour is unchanged |
| `cross\MacNative.cs` | decmpfs: writing LZFSE, verifying, swapping with `renamex_np` |
| `cross\LinuxNative.cs` | Btrfs (section 8) |
| `cross\Unix.cs` | Calls shared by the two systems: file info, permissions, owner, temporary file, unfinished-work record |
| `cross\Mounts.cs` | Mounted disks and file system type |
| `cross\Platform.cs` | Texts, methods, refusals and disks that differ per system |
| `cross\MainWindow.cs`, `cross\Controls.cs` | Avalonia window, table, disk bars, messages |
| `cross\SelfTest.cs` | `--selftest` |
| `cross\RomRedux.Cross.csproj` | The runtime identifier picks the system: `osx-*` → MAC, `linux-*` → LINUX, otherwise Windows (only to try the window here) |
| `tools\package_cross.py` | Makes the four packages on Windows |

Every system provides the same `Native` face: compress, decompress, on-disk size, inspection, protected folders,
scan starting points, "container" folders, chunk size.

## 7. Test

- On Windows: `tests\Test-Engine.ps1` still passes after the split; the Windows build of the `cross` project passed
  `--selftest` on WOF.
- On Mac and Linux: the **self-test** `RomRedux --selftest [folder]` (without a folder, `romredux-selftest` in the
  home folder). It opens a `run-…` folder under it and writes a big and a small text file, random data, a very small
  and an empty file, and a file in a subfolder with a Turkish name (permissions 0640, modified one day earlier).
  It compresses; checks the content digest, modification time, permissions and that the file looks compressed;
  decompresses and checks again; and checks that no temporary copy or unfinished-work record is left. If everything
  holds it prints `SONUÇ: hepsi tuttu.` ("all checks held"), deletes its folder and exits with 0. If not, it leaves
  the folder for inspection (1); if the folder is not accepted on that system, 2.
- The window and the self-test ran and passed on GitHub's macOS (Apple Silicon, Intel; APFS) and Ubuntu (Btrfs disk
  image) machines on 2026-12-14; ext4 was correctly refused. Later runs added Linux arm64 and real updates from
  0.4.0 to 0.5.0. A real user's folders have not been tried. Before real folders: the self-test, then one small
  folder, then the History report.

## 8. Linux: Btrfs

ext4 and xfs have no file compression; the Linux version accepts only **Btrfs** disks.

- **Compression is in place and the kernel's job:** `BTRFS_IOC_DEFRAG_RANGE` with the compression flag; the kernel
  rewrites the data itself, the content doesn't pass through the app. Then `fdatasync` and `FIEMAP` check that the
  extents are really compressed. Methods: Zstd, Zlib, LZO.
- **Decompressing** is as on the Mac: written to a plain temporary file (with the `FS_NOCOMP_FL` flag) and compared;
  owner, permissions, extended attributes (after the data and owner, otherwise the kernel deletes the capability
  info) and dates are copied; if no program holds it open it swaps in one step with `renameat2(RENAME_EXCHANGE)`.
  After verifying, `inotify` watches both files (open, write); `/proc` is scanned once more, uncached, right before
  the swap. The rule after the swap is as on the Mac (section 2, step 7).
- **Skipped:** files that share blocks through a snapshot or `cp --reflink` (rewriting takes space), `NOCOW` files
  (virtual disks, databases), immutable or append-only files, files held open (`/proc/*/fd`).
- **Sizes are approximate:** Btrfs doesn't report a compressed size per file; the saving is shared out from the
  change in free space, and the figures carry a `≈`. `Measure` shows "N / M files compressed".
- **Protected:** `/proc`, `/sys`, `/dev`, `/run`, `/boot`, `/etc`, `/bin`, `/usr/bin`, `/tmp`, `/var/log`,
  `/var/cache`, `/.snapshots`, swap files, the trash and the like.
- **Packages:** `RomRedux-Linux-x64.tar.gz`, `RomRedux-Linux-arm64.tar.gz`; inside, the `RomRedux` folder,
  `romredux.desktop`, an icon, `README.txt` (English) and `OKU-BENI.txt` (Turkish). The distributions on .NET 10's
  list (Fedora 43/44, openSUSE Leap 16, Ubuntu 22.04+, Debian 13, RHEL 8+…), glibc 2.27 or newer.
- **Memory file:** `~/.local/share/RomRedux/memory.json`. For system folders `sudo -E ./RomRedux`.
