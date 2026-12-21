#if MAC || LINUX
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RomRedux;

/// <summary>A file as lstat (macOS) or statx (Linux) sees it; times are seconds and nanoseconds.</summary>
record struct FileStat(
    uint Mode, uint Links, ulong Inode, ulong Device, uint Owner, uint Group, long Size, long Blocks, uint Flags,
    long AccessSec, long AccessNsec, long ModifySec, long ModifyNsec, long BirthSec, long BirthNsec, long ChangeSec, long ChangeNsec)
{
    public NodeId Id => new(Device, Inode);
    public FileVersion Version => new(Id, Size, ModifySec, ChangeSec, BirthSec, Links, Flags,
        (uint)ModifyNsec, (uint)ChangeNsec);
    public bool Regular => (Mode & 0xF000) == 0x8000;
    public DateTime Modified => DateTime.UnixEpoch.AddSeconds(ModifySec);
    public string Identity => $"{Device:X}:{Inode:X}";
    public bool SameFile(FileStat later) => later.Device == Device && later.Inode == Inode;

    /// <summary>Same file, same content as far as the system can tell without reading it.</summary>
    public bool Unchanged(FileStat later) =>
        SameFile(later) && later.Size == Size && later.ModifySec == ModifySec && later.ModifyNsec == ModifyNsec;

    /// <summary>Not even its rights, owner or extended attributes changed (a rename changes this too).</summary>
    public bool Untouched(FileStat later) => Unchanged(later) && later.ChangeSec == ChangeSec && later.ChangeNsec == ChangeNsec;
}

static partial class Native
{
    internal static string? TargetKey(string path) => Stat(path, out var st) ? TargetKey(st) : null;

    internal static string? TargetKey(FileStat st)
    {
        bool folder = (st.Mode & 0xF000) == 0x4000;
        if (!folder && (!st.Regular || st.Links != 1)) return null;
        return RepeatTarget.Key(st.Id, folder, st.BirthSec, st.BirthNsec);
    }

    public static bool Identity(string path, bool follow, out NodeId id, out bool directory, out uint links)
    {
        id = default;
        links = 0;
        directory = false;
        if (!Stat(path, out var st)) return false;
        if ((st.Mode & 0xF000) == 0xA000)
        {
            if (!follow) return false;
            try
            {
                if (File.ResolveLinkTarget(path, true) is not { } target || !Stat(target.FullName, out st)) return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        id = st.Id;
        links = st.Links;
        directory = (st.Mode & 0xF000) == 0x4000;
        return directory || st.Regular;
    }
}

/// <summary>A system call that failed, with its errno.</summary>
sealed class UnixError(int errno, string what) : Exception($"{what}: errno {errno}")
{
    public int Errno { get; } = errno;
}

/// <summary>What macOS and Linux share: the safe rewrite of a file through a copy beside it, and its clean-up.</summary>
static partial class Unix
{
    public const int EPERM = 1, ENOENT = 2, EACCES = 13, EBUSY = 16, EEXIST = 17, ETXTBSY = 26, ENOSPC = 28, EROFS = 30;

    /// <summary>A file written to this recently may still be in use; it is left for another run.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(10);

    /// <summary>The copies RomRedux writes beside a file start with this; scans never look at them.</summary>
    public const string TempPrefix = ".romredux~";

    [DllImport("libc", SetLastError = true)] static extern uint geteuid();
    [DllImport("libc", SetLastError = true)] static extern int chmod(byte[] path, uint mode);
    [DllImport("libc", SetLastError = true)] static extern int lchown(byte[] path, uint owner, uint group);
    [DllImport("libc", SetLastError = true)] static extern int unlink(byte[] path);
    [DllImport("libc", SetLastError = true)] static extern int fsync(int fd);

    public static readonly uint User = geteuid();
    public static bool Root => User == 0;

    /// <summary>A path as the system takes it: UTF-8, closed by a zero.</summary>
    public static byte[] Z(string path)
    {
        int n = Encoding.UTF8.GetByteCount(path);
        var bytes = new byte[n + 1];
        Encoding.UTF8.GetBytes(path, bytes);
        return bytes;
    }

    public static int Errno => Marshal.GetLastPInvokeError();

    public static void Check(int result, string what)
    {
        if (result != 0) throw new UnixError(Errno, what);
    }

    /// <summary>The outcome a failed system call stands for, with the reason the report gives.</summary>
    public static (Outcome, string?) Outcome(int errno) => errno switch
    {
        EPERM or EACCES => (RomRedux.Outcome.Denied, Engine.DeniedReason),
        EBUSY or ETXTBSY => (RomRedux.Outcome.Failed, L.N("kullanımda")),
        ENOSPC => (RomRedux.Outcome.Failed, L.N("disk dolu")),
        EROFS => (RomRedux.Outcome.Failed, L.N("disk salt okunur")),
        ENOENT => (RomRedux.Outcome.Failed, L.N("dosya artık yok")),
        _ => (RomRedux.Outcome.Failed, L.NF("hata {0}", errno)),
    };

    /// <summary>Maps whatever went wrong with one file to its outcome.</summary>
    public static (Outcome, string?) Outcome(Exception e) => e switch
    {
        UnixError u => Outcome(u.Errno),
        UnauthorizedAccessException => (RomRedux.Outcome.Denied, Engine.DeniedReason),
        _ => (RomRedux.Outcome.Failed, e.Message),
    };

    public static void SetMode(string path, uint mode) => Check(chmod(Z(path), mode & 0xFFF), "chmod");

    /// <summary>Gives the copy the original's owner and group; only what differs is asked for.</summary>
    public static void SetOwner(string path, FileStat now, FileStat want)
    {
        if (now.Owner == want.Owner && now.Group == want.Group) return;
        Check(lchown(Z(path), want.Owner, want.Group), "chown");
    }

    /// <summary>Gives a file or a folder to another user; when that cannot be done it stays as it is.</summary>
    public static void Own(string path, uint owner, uint group) => lchown(Z(path), owner, group);

    /// <summary>A rename during the wait may have put somebody else's file under the scratch name.</summary>
    public static bool Delete(string path, FileStat expected, bool verified = false)
    {
        if (!Native.Stat(path, out FileStat current)) return !verified && Errno == ENOENT;
        if (!expected.SameFile(current) || (verified && (!expected.Untouched(current) || current.Links != 1))) return false;
        if (unlink(Z(path)) != 0)
        {
            if (Errno == ENOENT) return !verified;
            throw new UnixError(Errno, "unlink");
        }
        return true;
    }

    // After an exchange only this code can retire a file. Exceptions leave both names to the journal.
    internal static (RomRedux.Outcome, string?) CompleteSwap(string path, FileStat original, string temp, FileStat copy,
        Native.Watcher watch, ref BusyRetry retry, CancellationToken ct)
    {
        var result = FinishSwap(path, original, temp, copy, watch, ref retry, ct);
        if (result == SwapEnd.Committed) return (RomRedux.Outcome.Changed, null);
        if (result == SwapEnd.Restored)
        {
            ct.ThrowIfCancellationRequested();
            return (RomRedux.Outcome.Failed, L.N("kullanımda"));
        }
        return result == SwapEnd.RollbackFailed
            ? (RomRedux.Outcome.Failed, L.NF("yazıldı, geri değiştirilemedi: {0}", temp))
            : (RomRedux.Outcome.Failed, L.N("Dosya kullanımda. İki kopya da korundu."));
    }

    internal enum SwapEnd { Committed, Restored, Conflict, RollbackFailed }

    // The original is now at temp. Never reverse an exchange with an unknown pathname, and never
    // remove the last known copy if another program moved or replaced the visible file.
    internal static SwapEnd FinishSwap(string path, FileStat original, string temp, FileStat copy,
        Native.Watcher watch, ref BusyRetry retry, CancellationToken ct)
    {
        if (!Engine.SafePath(path) || !Native.Stat(temp, out var old) || !original.SameFile(old) || old.Links != 1 ||
            !Native.Stat(path, out var current) || !MatchesAfterRename(copy, current)) return SwapEnd.Conflict;

        bool unchanged = MatchesAfterRename(original, old);
#if MAC
        if (unchanged) unchanged = Native.ReleasedAfterSwap(path, current, temp, old, watch, ref retry, ct);
#endif
        // On Linux inotify reports even a brief new open as activity. No wait or replay in that case.
        watch.Poll();
        if (watch.Copy || !Engine.SafePath(path) || !Native.Stat(path, out var visible) || !current.Untouched(visible) ||
            !Native.Stat(temp, out var prior) || !original.SameFile(prior) || prior.Links != 1) return SwapEnd.Conflict;
        if (unchanged && old.Untouched(prior) && !watch.Original)
        {
            watch.Poll();
            if (watch.Copy) return SwapEnd.Conflict;
            if (!watch.Original)
                return Delete(temp, prior, verified: true) ? SwapEnd.Committed : SwapEnd.Conflict;
        }

        // Restore only if the visible copy still belongs to this transaction and is untouched and idle.
        bool copyHeld = Native.HeldOpen(path);
        watch.Poll();
        if (watch.Copy || copyHeld || !Engine.SafePath(path) ||
            !Native.Stat(path, out var latest) || !current.Untouched(latest) ||
            !Native.Stat(temp, out var previous) || !original.SameFile(previous) || previous.Links != 1)
            return SwapEnd.Conflict;
        if (Native.Exchange(temp, path) != 0) return SwapEnd.RollbackFailed;

        bool held = Native.HeldOpen(temp);
        watch.Poll();
        if (watch.Copy || held || !Engine.SafePath(path) || !Native.Stat(path, out var restored) || !original.SameFile(restored) ||
            !Native.Stat(temp, out var discard) || !MatchesAfterRename(copy, discard)) return SwapEnd.Conflict;
        return Delete(temp, discard, verified: true) ? SwapEnd.Restored : SwapEnd.Conflict;
    }

    // A rename changes ctime. Check the fields that survive it, then use the new ctime for subsequent checks.
    static bool MatchesAfterRename(FileStat before, FileStat now) =>
        before.Unchanged(now) && now.Links == 1 && before.Mode == now.Mode && before.Owner == now.Owner &&
        before.Group == now.Group && before.Flags == now.Flags;

    public static void Sync(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Check(fsync((int)file.SafeFileHandle.DangerousGetHandle()), "fsync");
    }

    /// <summary>The two files read back the same, byte for byte.</summary>
    public static bool SameContent(string a, string b, out string digest, CancellationToken ct = default)
    {
        digest = "";
        const int Block = 1 << 20;
        using var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        using var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        if (x.Length != y.Length) return false;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] bx = new byte[Block], by = new byte[Block];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int nx = x.ReadAtLeast(bx, Block, throwOnEndOfStream: false);
            int ny = y.ReadAtLeast(by, Block, throwOnEndOfStream: false);
            if (nx != ny) return false;
            if (nx == 0)
            {
                digest = Convert.ToHexString(hash.GetHashAndReset());
                return true;
            }
            if (!bx.AsSpan(0, nx).SequenceEqual(by.AsSpan(0, ny))) return false;
            hash.AppendData(bx, 0, nx);
        }
    }

    // Free space can shrink between the inventory and the actual copy.
    public static void CheckRoom(string path, long length)
    {
        long free = new DriveInfo(Native.VolumeOf(path)).AvailableFreeSpace;
        if (free - Engine.DecompressReserve < length) throw new UnixError(ENOSPC, "restore");
    }

    /// <summary>A new, empty, hidden file in the same folder: a rename between the two never leaves the disk.</summary>
    public static string NewTemp(string path, FileStat original, out FileStat created)
    {
        if (!Engine.SafePath(path)) throw new UnixError(EBUSY, "parent");
        string dir = System.IO.Path.GetDirectoryName(path)!;
        for (int i = 0; ; i++)
        {
            string temp = System.IO.Path.Combine(dir, $"{TempPrefix}{Guid.NewGuid():N}.tmp");
            try
            {
                new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1).Dispose();
            }
            catch (IOException) when (i < 3 && File.Exists(temp)) { continue; }
            if (!Native.Stat(temp, out created)) throw new UnixError(Errno, "stat");
            try { Journal.Note(temp, path, created, original); }
            catch { Delete(temp, created); throw; }
            return temp;
        }
    }

}
#endif
