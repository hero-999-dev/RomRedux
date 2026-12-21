#if LINUX
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace RomRedux;

// Btrfs's own transparent compression. Unlike macOS, Linux has a call that compresses a file in place: the kernel
// rewrites its blocks compressed (a defragment with compression), the same thing `btrfs filesystem defragment -c`
// does, and a file being written meanwhile stays whole. Only the way back goes through a copy beside the file.
// ext4 and xfs have no such compression; RomRedux refuses them.
static partial class Native
{
    // ---------------------------------------------------------------- what the engine asks

    public const int ClusterSize = 4096;

    /// <summary>Btrfs compresses a file in independent pieces of up to 128 KB.</summary>
    public const int ChunkSize = 128 * 1024;

    /// <summary>
    /// Btrfs tells no one but root how small a compressed file has become; a run's gain is what the disk gained,
    /// shared out among the targets by the bytes changed in each.
    /// </summary>
    public const bool PerFileSizes = false;

    public const StringComparison PathComparison = StringComparison.Ordinal;

    public const int DefaultZstdLevel = 3, MaxZstdLevel = 15;
    static int zstdLevel = DefaultZstdLevel;

    /// <summary>The ZSTD level in use: the chosen one where the kernel takes a level, Btrfs's own 3 elsewhere.</summary>
    public static int ZstdLevel
    {
        get => LevelSupported ? zstdLevel : DefaultZstdLevel;
        set => zstdLevel = value is >= 1 and <= MaxZstdLevel ? value : DefaultZstdLevel;
    }

    /// <summary>The compressing defragment takes a level since Linux 6.15. Cleared when a kernel refuses the flag.</summary>
    internal static bool LevelSupported { get; set; } = Environment.OSVersion.Version >= new Version(6, 15);

    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static readonly string[] BuiltInProtected =
    [
        "/proc", "/sys", "/dev", "/run", "/boot", "/efi", "/snap", "/tmp", "/var/tmp", "/var/cache", "/var/log", "/var/lib/snapd",
        "/.snapshots", "/lost+found", "/etc", "/bin", "/sbin", "/usr/bin", "/usr/sbin", "/swap", "/swapfile",
        Path.Combine(Home, ".local", "share", "Trash"),
    ];

    public static bool IsProtectedName(string name) =>
        name is "lost+found" or ".snapshots" or "@snapshots"
        || name.StartsWith(".Trash-", StringComparison.Ordinal) || name == ".Trash"
        || name.StartsWith(Unix.TempPrefix, StringComparison.Ordinal);

    static readonly Regex Container = new(
        @"^/(home|home/[^/]+|home/[^/]+/\.local|home/[^/]+/\.local/share|home/[^/]+/\.var/app|root|opt|usr|usr/share|usr/lib|usr/lib64|usr/local|var/lib/flatpak|var/lib/flatpak/app|var/lib/flatpak/runtime)$",
        RegexOptions.CultureInvariant);

    // Caches, virtual machines and databases change all the time: never offered, though the user may add them by hand.
    static readonly Regex NeverSuggested = new(
        @"/\.cache$|/\.local/share/Trash$|/\.local/share/containers$|/\.local/share/gnome-boxes$|/\.var/app/[^/]+/cache$" +
        @"|^/var/lib/(docker|containers|libvirt|mysql|postgresql|machines)$|^/usr/lib/modules$|^/usr/lib/firmware$",
        RegexOptions.CultureInvariant);

    public static bool IsContainer(string normalizedPath) => Container.IsMatch(normalizedPath);

    public static bool IsNeverSuggested(string path) => NeverSuggested.IsMatch(path);

    public static IEnumerable<string> ScanRoots() =>
        new[] { "/home", "/opt", "/usr", "/var/lib/flatpak", "/srv" }.Where(p => Directory.Exists(p) && IsBtrfs(p));

    public static string VolumeOf(string path) => Mounts.Of(path, PathComparison);

    /// <summary>Has Btrfs finish what it was writing, so the free space it reports is the space after the run.</summary>
    public static void Flush(string volume)
    {
        try
        {
            using SafeHandleZero dir = OpenPath(volume, O_RDONLY | O_DIRECTORY);
            syncfs(dir.Fd);
        }
        catch (UnixError) { }
    }

    /// <summary>Btrfs, as statfs says.</summary>
    public static unsafe bool IsBtrfs(string path)
    {
        byte* buf = stackalloc byte[256];
        return statfs(Unix.Z(path), buf) == 0 && *(long*)buf == BTRFS_SUPER_MAGIC;
    }

    static readonly ConcurrentDictionary<ulong, bool> BtrfsDevices = new();

    public static (long OnDisk, bool Compressed, bool Blocked) Probe(string path, long length) =>
        Inspect(path, length, out _);

    public static (long OnDisk, bool Compressed, bool Blocked) Inspect(string path, long length, out FileVersion version) =>
        InspectMeasured(path, length, out version, out _);

    internal static (long OnDisk, bool Compressed, bool Blocked) InspectMeasured(string path, long length,
        out FileVersion version, out bool reliable)
    {
        reliable = false;
        version = default;
        if (!Stat(path, out FileStat st) || st.Size != length) return (length, false, true);
        version = st.Version;
        reliable = true;
        long onDisk = st.Blocks * 512;
        if (!st.Regular || st.Links != 1 || (st.Flags & (STATX_ATTR_IMMUTABLE | STATX_ATTR_APPEND)) != 0) return (onDisk, false, true);
        if (!BtrfsDevices.GetOrAdd(st.Device, _ => IsBtrfs(path))) return (onDisk, false, true);
        try
        {
            using SafeHandleZero file = OpenPath(path, O_RDONLY | O_NOFOLLOW | O_NOATIME_IF_OWNER(st));
            var map = Extents(file.Fd, sync: false);
            bool nocow = (InodeFlags(file.Fd) & FS_NOCOW_FL) != 0;
            return (onDisk, map.Encoded, map.Shared || nocow);
        }
        catch (UnixError)
        {
            reliable = false;
            return (onDisk, false, false);
        }
    }

    internal static (Outcome, string?) CompressFile(string path, Algorithm algorithm, CancellationToken ct = default,
        FileVersion? expected = null, Protection? protection = null)
    {
        try
        {
            if (!Stat(path, out FileStat st)) return Unix.Outcome(Unix.Errno);
            if (expected is { } queued && st.Version != queued)
                return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
            if (!st.Regular || st.Links != 1 || (st.Flags & (STATX_ATTR_IMMUTABLE | STATX_ATTR_APPEND)) != 0 || st.Size <= ClusterSize) return (Outcome.Skipped, null);
            if (!IsBtrfs(path)) return (Outcome.Skipped, null);
            var retry = new BusyRetry();
            using SafeHandleZero file = OpenWhenReady(path, st, ref retry, ct, () => OpenForDefrag(path));
            using var watch = Watcher.On(path);
            if (!Ready(path, st, file.Fd, watch, ref retry, ct)) return (Outcome.Failed, L.N("kullanımda"));
            // A snapshot or clone may have been created while the file was busy. The sync also writes out what is
            // still only in memory: newer kernels (seen on 7.3) pass over such data and leave it uncompressed.
            var before = Extents(file.Fd, sync: true);
            // Rewriting a block another file or a snapshot shares would give it a second copy: the disk would fill.
            if (before.Shared || (InodeFlags(file.Fd) & FS_NOCOW_FL) != 0) return (Outcome.Skipped, null);
            uint type = algorithm switch { Algorithm.Zlib => 1u, Algorithm.Lzo => 2u, _ => 3u };
            // With the level flag the same four bytes hold the type in the first and the level in the second.
            bool level = type == 3 && LevelSupported && zstdLevel != DefaultZstdLevel;
            var args = new DefragRangeArgs
            {
                Start = 0,
                Length = ulong.MaxValue,
                Flags = BTRFS_DEFRAG_RANGE_COMPRESS | BTRFS_DEFRAG_RANGE_START_IO | (level ? BTRFS_DEFRAG_RANGE_COMPRESS_LEVEL : 0),
                ExtentThreshold = 0,
                CompressType = level ? type | (uint)zstdLevel << 8 : type,
            };
            watch.Poll();
            if (protection?.Denies(path) ?? !Engine.SafePath(path)) return (Outcome.Failed, L.N("doğrulanamadı"));
            if (watch.Original || !StillSame(path, st)) return (Outcome.Failed, L.N("kullanımda"));
            ct.ThrowIfCancellationRequested();
            // Defragmentation can make partial progress. Never replay it or a later sync.
            int done = ioctl(file.Fd, BTRFS_IOC_DEFRAG_RANGE, ref args);
            if (done != 0 && level && Unix.Errno == EOPNOTSUPP)
            {
                // The kernel checks the flags before it touches the file: nothing has been rewritten yet,
                // so this is the first defragment, not a replay. From here on the default level is used.
                LevelSupported = false;
                args.Flags &= ~BTRFS_DEFRAG_RANGE_COMPRESS_LEVEL;
                args.CompressType = type;
                watch.Poll();
                if (watch.Original || !StillSame(path, st)) return (Outcome.Failed, L.N("kullanımda"));
                done = ioctl(file.Fd, BTRFS_IOC_DEFRAG_RANGE, ref args);
            }
            if (done != 0) return Unix.Outcome(Unix.Errno);
            Unix.Check(fdatasync(file.Fd), "fdatasync");
            // Btrfs keeps a piece uncompressed when compressing it would not save room; a file with none compressed was not worth it.
            return Extents(file.Fd, sync: true).Encoded ? (Outcome.Changed, null) : (Outcome.NoGain, null);
        }
        catch (Exception e) when (e is UnixError or IOException or UnauthorizedAccessException)
        {
            return Unix.Outcome(e);
        }
    }

    /// <summary>
    /// The defragment needs a file this user may write to. A program file in use cannot be opened for writing,
    /// but the kernel takes a read-only handle when the user has the right to write.
    /// </summary>
    static SafeHandleZero OpenForDefrag(string path)
    {
        try { return OpenPath(path, O_RDONLY | O_NOFOLLOW); }
        catch (UnixError e) when (e.Errno is Unix.EPERM or Unix.EACCES) { return OpenPath(path, O_RDWR | O_NOFOLLOW); }
    }

    // On Linux FileStream's non-blocking shared flock reports an exclusive lock as EWOULDBLOCK
    // (EAGAIN). Retry only the open, before reading or creating a copy, with the same per-file budget.
    static T OpenWhenReady<T>(string path, FileStat st, ref BusyRetry retry, CancellationToken ct, Func<T> open)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try { return open(); }
            catch (Exception e) when (e is UnixError { Errno: Unix.EBUSY or Unix.ETXTBSY }
                or IOException { HResult: EAGAIN or Unix.EBUSY or Unix.ETXTBSY })
            {
                if (!retry.Wait(ct) || !StillSame(path, st)) throw new UnixError(Unix.EBUSY, "open");
            }
        }
    }

    static bool StillSame(string path, FileStat original) =>
        Stat(path, out FileStat now) && original.Untouched(now);

    static bool SameFile(int fd, FileStat original) =>
        Stat(fd, "", AT_EMPTY_PATH, out FileStat opened) && original.Untouched(opened);

    // The watch covers new opens and writes, including while /proc is being read. Only a pre-existing
    // reader can cause a wait. Changes, replacements and missed events always stop this operation.
    static bool Ready(string path, FileStat original, int fd, Watcher watch, ref BusyRetry retry, CancellationToken ct,
        string? temp = null, FileStat copy = default)
    {
        if (!SameFile(fd, original)) return false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            bool held = OpenFiles.Has(original, fd, temp == null ? null : copy);
            if (!StillSame(path, original) || (temp != null && !StillSame(temp, copy))) return false;
            watch.Poll();
            if (watch.Original || watch.Copy) return false;
            if (!held) return true;
            if (!retry.Wait(ct)) return false;
        }
    }

    internal static (Outcome, string?) DecompressFile(string path, CancellationToken ct = default,
        FileVersion? expected = null, Protection? protection = null)
    {
        try
        {
            if (!Stat(path, out FileStat st)) return Unix.Outcome(Unix.Errno);
            if (expected is { } queued && st.Version != queued)
                return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
            if (!st.Regular || st.Links > 1 || (st.Flags & (STATX_ATTR_IMMUTABLE | STATX_ATTR_APPEND)) != 0) return (Outcome.Skipped, null);
            var retry = new BusyRetry();
            uint flags;
            using (SafeHandleZero file = OpenWhenReady(path, st, ref retry, ct, () => OpenPath(path, O_RDONLY | O_NOFOLLOW)))
            {
                var map = Extents(file.Fd, sync: false);
                if (!map.Encoded || map.Shared) return (Outcome.Skipped, null);
                flags = InodeFlags(file.Fd);
                if ((flags & FS_NOCOW_FL) != 0) return (Outcome.Skipped, null);
            }
            if (st.Owner != Unix.User && !Unix.Root) return (Outcome.Denied, Engine.DeniedReason);
            if (DateTime.UtcNow - st.Modified < Unix.Settle) return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
            using var from = OpenWhenReady(path, st, ref retry, ct,
                () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.SequentialScan));
            return Rewrite(path, st, flags, from, retry, ct, protection);
        }
        catch (Exception e) when (e is UnixError or IOException or UnauthorizedAccessException)
        {
            return Unix.Outcome(e);
        }
    }

    public static List<string> Recover(Engine? protection = null) => Unix.Journal.Recover(protection);

    internal static int Exchange(string a, string b) =>
        renameat2(AT_FDCWD, Unix.Z(a), AT_FDCWD, Unix.Z(b), RENAME_EXCHANGE);

    public static long SizeOnDisk(string path, long fallback) => Probe(path, fallback).OnDisk;

    /// <summary>
    /// The way back: a plain copy is written beside the file with compression held off, read back and compared,
    /// and the two change places in one step. The original is never written to.
    /// </summary>
    static (Outcome, string?) Rewrite(string path, FileStat st, uint flags, FileStream from, BusyRetry retry, CancellationToken ct,
        Protection? protection)
    {
        int fd = (int)from.SafeFileHandle.DangerousGetHandle();
        if (!SameFile(fd, st) || !StillSame(path, st)) return (Outcome.Failed, L.N("kullanımda"));
        using var lease = Unix.Journal.Enter();
        Unix.CheckRoom(path, st.Size);
        string temp = Unix.NewTemp(path, st, out FileStat cleanup);
        bool exchanged = false;
        try
        {
            using (SafeHandleZero t = OpenPath(temp, O_RDONLY))
                SetInodeFlags(t.Fd, (InodeFlags(t.Fd) | FS_NOCOMP_FL) & ~FS_COMPR_FL);
            using (var to = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.None, 1 << 20))
                from.CopyTo(to, 1 << 20);
            if (!Stat(temp, out FileStat made)) throw new UnixError(Unix.Errno, "statx");
            if (!cleanup.SameFile(made)) return (Outcome.Failed, L.N("kullanımda"));
            Unix.SetOwner(temp, made, st);
            Unix.SetMode(temp, st.Mode);
            // After the data and the owner: the kernel drops a file's capabilities when it is written to or changes hands.
            CopyAttributes(path, temp);
            Unix.Sync(temp);
            using (SafeHandleZero t = OpenPath(temp, O_RDONLY))
            {
                if (Extents(t.Fd, sync: true).Encoded) return (Outcome.Skipped, null);
                // Compression held off only while writing: from now on the file follows the disk's rules as the original did.
                SetInodeFlags(t.Fd, (flags & ~FS_NOCOMP_FL) | (InodeFlags(t.Fd) & FS_NOCOW_FL));
            }
            SetTimes(temp, st);

            if (!Stat(temp, out FileStat copy) || !cleanup.SameFile(copy) || !copy.Regular)
                return (Outcome.Failed, L.N("doğrulanamadı"));
            if (!Unix.SameContent(path, temp, out string digest, ct)) return (Outcome.Failed, L.N("doğrulanamadı"));
            // From here RomRedux opens neither file again: every open or write the kernel reports is another program's.
            using var watch = Watcher.On(path, temp);
            if (!Ready(path, st, fd, watch, ref retry, ct, temp, copy)) return (Outcome.Failed, L.N("kullanımda"));
            var current = Extents(fd, sync: false);
            if (!current.Encoded || current.Shared || InodeFlags(fd) != flags) return (Outcome.Skipped, null);
            watch.Poll();
            if (watch.Original || watch.Copy || (protection?.Denies(path) ?? !Engine.SafePath(path)) || !StillSame(path, st) || !StillSame(temp, copy))
                return (Outcome.Failed, L.N("kullanımda"));

            ct.ThrowIfCancellationRequested();
            Unix.Journal.Swapping(temp, path, copy, st, digest);
            watch.Poll();
            if (watch.Original || watch.Copy || (protection?.Denies(path) ?? !Engine.SafePath(path)) || !StillSame(path, st) || !StillSame(temp, copy))
                return (Outcome.Failed, L.N("kullanımda"));
            ct.ThrowIfCancellationRequested();
            Unix.Check(Exchange(temp, path), "renameat2");
            exchanged = true;
            return Unix.CompleteSwap(path, st, temp, copy, watch, ref retry, ct);
        }
        finally
        {
            if (!exchanged) Unix.Delete(temp, cleanup);
        }
    }

    /// <summary>
    /// Copies every extended attribute: user ones, ACLs (system.posix_acl_*), SELinux labels, capabilities.
    /// One that cannot be set leaves the file as it is, unless the copy already carries the same value.
    /// </summary>
    static void CopyAttributes(string from, string to)
    {
        byte[] f = Unix.Z(from), t = Unix.Z(to);
        long size = llistxattr(f, null, 0);
        if (size < 0) throw new UnixError(Unix.Errno, "llistxattr");
        if (size == 0) return;
        var names = new byte[size];
        size = llistxattr(f, names, (nuint)names.Length);
        if (size < 0) throw new UnixError(Unix.Errno, "llistxattr");
        foreach (string name in Encoding.UTF8.GetString(names, 0, (int)size).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            byte[] n = Unix.Z(name);
            byte[] value = Get(f, n, name) ?? throw new UnixError(Unix.Errno, "lgetxattr " + name);
            if (lsetxattr(t, n, value, (nuint)value.Length, 0) == 0) continue;
            int errno = Unix.Errno;
            if (Get(t, n, name) is { } there && there.AsSpan().SequenceEqual(value)) continue;
            throw new IOException(L.NF("ek bilgi kopyalanamadı: {0}", $"{name} (errno {errno})"));
        }

        static byte[]? Get(byte[] path, byte[] n, string name)
        {
            long length = lgetxattr(path, n, null, 0);
            if (length < 0) return null;
            var value = new byte[length];
            length = lgetxattr(path, n, value, (nuint)value.Length);
            return length < 0 ? null : value[..(int)length];
        }
    }

    // ---------------------------------------------------------------- file facts

    const uint STATX_ATTR_IMMUTABLE = 0x10, STATX_ATTR_APPEND = 0x20;
    const uint FS_COMPR_FL = 0x4, FS_NOCOMP_FL = 0x400, FS_NOCOW_FL = 0x800000;
    const long BTRFS_SUPER_MAGIC = 0x9123683E;

    /// <summary>statx without following a link; the file flags field holds the statx attributes here.</summary>
    public static bool Stat(string path, out FileStat st) => Stat(AT_FDCWD, path, AT_SYMLINK_NOFOLLOW, out st);

    static unsafe bool Stat(int dir, string path, int flags, out FileStat st)
    {
        byte* b = stackalloc byte[256];
        if (statx(dir, Unix.Z(path), flags, STATX_BASIC_STATS | STATX_BTIME, b) != 0)
        {
            st = default;
            return false;
        }
        ulong device = ((ulong)*(uint*)(b + 136) << 32) | *(uint*)(b + 140);
        bool knownBirth = (*(uint*)b & STATX_BTIME) != 0;
        st = new FileStat(
            Mode: *(ushort*)(b + 28), Links: *(uint*)(b + 16), Inode: *(ulong*)(b + 32), Device: device,
            Owner: *(uint*)(b + 20), Group: *(uint*)(b + 24), Size: *(long*)(b + 40), Blocks: *(long*)(b + 48),
            Flags: (uint)*(ulong*)(b + 8),
            AccessSec: *(long*)(b + 64), AccessNsec: *(uint*)(b + 72), ModifySec: *(long*)(b + 112), ModifyNsec: *(uint*)(b + 120),
            BirthSec: knownBirth ? *(long*)(b + 80) : 0, BirthNsec: knownBirth ? *(uint*)(b + 88) : 0,
            ChangeSec: *(long*)(b + 96), ChangeNsec: *(uint*)(b + 104));
        return true;
    }

    static int O_NOATIME_IF_OWNER(FileStat st) => st.Owner == Unix.User ? O_NOATIME : 0;

    static unsafe void SetTimes(string path, FileStat st)
    {
        long* times = stackalloc long[4] { st.AccessSec, st.AccessNsec, st.ModifySec, st.ModifyNsec };
        Unix.Check(utimensat(AT_FDCWD, Unix.Z(path), times, AT_SYMLINK_NOFOLLOW), "utimensat");
    }

    static unsafe uint InodeFlags(int fd)
    {
        long flags = 0;
        return ioctl(fd, FS_IOC_GETFLAGS, &flags) == 0 ? (uint)flags : 0;
    }

    static unsafe void SetInodeFlags(int fd, uint value)
    {
        long flags = value;
        if (ioctl(fd, FS_IOC_SETFLAGS, &flags) != 0) throw new UnixError(Unix.Errno, "FS_IOC_SETFLAGS");
    }

    /// <summary>Walks the file's extents: is any piece compressed, is any shared with another file or a snapshot.</summary>
    static unsafe (bool Encoded, bool Shared) Extents(int fd, bool sync)
    {
        const int Count = 128, Head = 32, Size = 56;
        byte* buf = stackalloc byte[Head + Count * Size];
        ulong start = 0;
        bool encoded = false, shared = false;
        while (true)
        {
            new Span<byte>(buf, Head + Count * Size).Clear();
            *(ulong*)buf = start;
            *(ulong*)(buf + 8) = ulong.MaxValue - start;
            *(uint*)(buf + 16) = sync ? FIEMAP_FLAG_SYNC : 0;
            *(uint*)(buf + 24) = Count;
            if (ioctl(fd, FS_IOC_FIEMAP, buf) != 0) throw new UnixError(Unix.Errno, "FIEMAP");
            uint mapped = *(uint*)(buf + 20);
            if (mapped == 0) return (encoded, shared);
            bool last = false;
            for (int i = 0; i < mapped; i++)
            {
                byte* e = buf + Head + i * Size;
                uint flags = *(uint*)(e + 40);
                encoded |= (flags & FIEMAP_EXTENT_ENCODED) != 0;
                shared |= (flags & FIEMAP_EXTENT_SHARED) != 0;
                last |= (flags & FIEMAP_EXTENT_LAST) != 0;
                start = *(ulong*)e + *(ulong*)(e + 16);
            }
            if (last || shared) return (encoded, shared);
        }
    }

    /// <summary>
    /// The files processes visible to this user hold open, by disk and inode. Concurrent workers can share
    /// a scan only if it began after they asked. A retry never reuses a stale answer.
    /// </summary>
    static class OpenFiles
    {
        static readonly object Gate = new();
        static Dictionary<(ulong, ulong), int>? open;
        static long generation;

        public static bool Has(FileStat file, int? ownFd = null, FileStat? copy = null)
        {
            long previous = Volatile.Read(ref generation);
            lock (Gate)
            {
                if (open == null || previous == generation)
                {
                    Interlocked.Increment(ref generation);
                    open = null;
                    open = Read();
                }
                return (open.TryGetValue((file.Device, file.Inode), out int holder) && holder != ownFd)
                    || (copy is { } temp && open.ContainsKey((temp.Device, temp.Inode)));
            }
        }

        static unsafe Dictionary<(ulong, ulong), int> Read()
        {
            var set = new Dictionary<(ulong, ulong), int>();
            byte* b = stackalloc byte[256];
            foreach (string proc in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(proc), out int pid)) continue;
                IEnumerable<string> fds;
                try { fds = Directory.GetFiles(Path.Combine(proc, "fd")); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (string fd in fds)
                {
                    // Following the link: the file the descriptor stands for.
                    if (statx(AT_FDCWD, Unix.Z(fd), 0, STATX_BASIC_STATS, b) != 0) continue;
                    ulong device = ((ulong)*(uint*)(b + 136) << 32) | *(uint*)(b + 140);
                    // Ignore only our operation's own descriptor. A second handle, even in this process,
                    // or a descriptor belonging to any other process always counts as a holder.
                    var key = (device, *(ulong*)(b + 32));
                    if (pid != Environment.ProcessId || !int.TryParse(Path.GetFileName(fd), out int number) ||
                        !set.TryAdd(key, number)) set[key] = -1;
                }
            }
            return set;
        }
    }

    /// <summary>Some program of this user holds the file open; the journal waits for it before settling a copy.</summary>
    public static bool HeldOpen(string path) => !Stat(path, out FileStat st) || OpenFiles.Has(st);

    /// <summary>
    /// The kernel's own notice (inotify) of any program, of any user, opening, writing or closing after a write
    /// the original or the copy. It follows the files, not their names, so it keeps watching across the change.
    /// </summary>
    internal sealed class Watcher : IDisposable
    {
        readonly int fd, original, copy;
        public bool Original { get; private set; }
        public bool Copy { get; private set; }

        Watcher(int fd, int original, int copy) => (this.fd, this.original, this.copy) = (fd, original, copy);

        public static Watcher On(string originalPath, string? copyPath = null)
        {
            int fd = inotify_init1(IN_NONBLOCK | O_CLOEXEC);
            if (fd < 0) throw new UnixError(Unix.Errno, "inotify_init1");
            int a = inotify_add_watch(fd, Unix.Z(originalPath), IN_OPEN | IN_MODIFY | IN_CLOSE_WRITE | IN_DONT_FOLLOW);
            int b = a < 0 || copyPath == null ? -1 : inotify_add_watch(fd, Unix.Z(copyPath), IN_OPEN | IN_MODIFY | IN_CLOSE_WRITE | IN_DONT_FOLLOW);
            if (a < 0 || (copyPath != null && b < 0))
            {
                int errno = Unix.Errno;
                close(fd);
                throw new UnixError(errno, "inotify_add_watch");
            }
            return new Watcher(fd, a, b);
        }

        /// <summary>Reads what has come; a read that fails other than "nothing yet" counts as seen on both.</summary>
        public unsafe void Poll()
        {
            byte* b = stackalloc byte[4096];
            while (true)
            {
                long n = read(fd, b, 4096);
                if (n < 0)
                {
                    if (Unix.Errno != EAGAIN) Original = Copy = true;
                    return;
                }
                if (n == 0) return;
                // struct inotify_event: int wd, uint mask, uint cookie, uint len, then len bytes of name.
                for (long at = 0; at + 16 <= n; at += 16 + *(uint*)(b + at + 12))
                {
                    int wd = *(int*)(b + at);
                    if (wd < 0) Original = Copy = true; // IN_Q_OVERFLOW
                    else if (wd == original) Original = true;
                    else if (wd == copy) Copy = true;
                }
            }
        }

        public void Dispose() => close(fd);
    }

    // ---------------------------------------------------------------- libc

    [StructLayout(LayoutKind.Sequential)]
    struct DefragRangeArgs
    {
        public ulong Start, Length, Flags;
        public uint ExtentThreshold, CompressType;
        public uint Unused0, Unused1, Unused2, Unused3;
    }

    sealed class SafeHandleZero(int fd) : IDisposable
    {
        public int Fd { get; } = fd;
        public void Dispose() => close(Fd);
    }

    static SafeHandleZero OpenPath(string path, int flags)
    {
        int fd = open(Unix.Z(path), flags | O_CLOEXEC);
        if (fd < 0) throw new UnixError(Unix.Errno, "open");
        return new SafeHandleZero(fd);
    }

    const int AT_FDCWD = -100, AT_SYMLINK_NOFOLLOW = 0x100, AT_EMPTY_PATH = 0x1000;
    const uint STATX_BASIC_STATS = 0x7FF, STATX_BTIME = 0x800;
    const int O_RDONLY = 0, O_RDWR = 2, O_CLOEXEC = 0x80000, O_NOATIME = 0x40000;
    const uint RENAME_EXCHANGE = 2;
    const int IN_NONBLOCK = 0x800, EAGAIN = 11;
    const uint IN_MODIFY = 0x2, IN_CLOSE_WRITE = 0x8, IN_OPEN = 0x20, IN_DONT_FOLLOW = 0x02000000;
    const ulong BTRFS_DEFRAG_RANGE_COMPRESS = 1, BTRFS_DEFRAG_RANGE_START_IO = 2, BTRFS_DEFRAG_RANGE_COMPRESS_LEVEL = 4;
    const int EOPNOTSUPP = 95;
    const ulong BTRFS_IOC_DEFRAG_RANGE = 0x40309410, FS_IOC_FIEMAP = 0xC020660B, FS_IOC_GETFLAGS = 0x80086601, FS_IOC_SETFLAGS = 0x40086602;
    const uint FIEMAP_FLAG_SYNC = 0x1, FIEMAP_EXTENT_LAST = 0x1, FIEMAP_EXTENT_ENCODED = 0x8, FIEMAP_EXTENT_SHARED = 0x2000;

    // O_DIRECTORY and O_NOFOLLOW have other numbers on arm64 Linux.
    static readonly bool Arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
    static readonly int O_DIRECTORY = Arm ? 0x4000 : 0x10000, O_NOFOLLOW = Arm ? 0x8000 : 0x20000;

    [DllImport("libc", SetLastError = true)] static extern unsafe int statx(int dirfd, byte[] path, int flags, uint mask, byte* buf);
    [DllImport("libc", SetLastError = true)] static extern unsafe int statfs(byte[] path, byte* buf);
    [DllImport("libc", SetLastError = true)] static extern int open(byte[] path, int flags);
    [DllImport("libc", SetLastError = true)] static extern int close(int fd);
    [DllImport("libc", SetLastError = true)] static extern unsafe long read(int fd, byte* buf, nuint count);
    [DllImport("libc", SetLastError = true)] static extern int inotify_init1(int flags);
    [DllImport("libc", SetLastError = true)] static extern int inotify_add_watch(int fd, byte[] path, uint mask);
    [DllImport("libc", SetLastError = true)] static extern int fdatasync(int fd);
    [DllImport("libc", SetLastError = true)] static extern int syncfs(int fd);
    [DllImport("libc", SetLastError = true)] static extern int ioctl(int fd, ulong request, ref DefragRangeArgs args);
    [DllImport("libc", SetLastError = true)] static extern unsafe int ioctl(int fd, ulong request, void* arg);
    [DllImport("libc", SetLastError = true)] static extern int renameat2(int olddirfd, byte[] oldpath, int newdirfd, byte[] newpath, uint flags);
    [DllImport("libc", SetLastError = true)] static extern unsafe int utimensat(int dirfd, byte[] path, long* times, int flags);
    [DllImport("libc", SetLastError = true)] static extern long llistxattr(byte[] path, byte[]? names, nuint size);
    [DllImport("libc", SetLastError = true)] static extern long lgetxattr(byte[] path, byte[] name, byte[]? value, nuint size);
    [DllImport("libc", SetLastError = true)] static extern int lsetxattr(byte[] path, byte[] name, byte[] value, nuint size, int flags);
}
#endif
