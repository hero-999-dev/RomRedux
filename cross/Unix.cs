#if MAC || LINUX
using System.Runtime.InteropServices;
using System.Text;

namespace RomRedux;

/// <summary>A file as lstat (macOS) or statx (Linux) sees it; times are seconds and nanoseconds.</summary>
record struct FileStat(
    uint Mode, uint Links, ulong Inode, ulong Device, uint Owner, uint Group, long Size, long Blocks, uint Flags,
    long AccessSec, long AccessNsec, long ModifySec, long ModifyNsec, long BirthSec, long BirthNsec, long ChangeSec, long ChangeNsec)
{
    public bool Regular => (Mode & 0xF000) == 0x8000;
    public DateTime Modified => DateTime.UnixEpoch.AddSeconds(ModifySec);

    /// <summary>Same file, same content as far as the system can tell without reading it.</summary>
    public bool Unchanged(FileStat later) =>
        later.Inode == Inode && later.Size == Size && later.ModifySec == ModifySec && later.ModifyNsec == ModifyNsec;

    /// <summary>Not even its rights, owner or extended attributes changed (a rename changes this too).</summary>
    public bool Untouched(FileStat later) => Unchanged(later) && later.ChangeSec == ChangeSec && later.ChangeNsec == ChangeNsec;
}

/// <summary>A system call that failed, with its errno.</summary>
sealed class UnixError(int errno, string what) : Exception($"{what}: errno {errno}")
{
    public int Errno { get; } = errno;
}

/// <summary>What macOS and Linux share: the safe rewrite of a file through a copy beside it, and its clean-up.</summary>
static class Unix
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
    [DllImport("libc", SetLastError = true)] static extern int rename(byte[] from, byte[] to);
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

    public static void Delete(string path)
    {
        if (unlink(Z(path)) != 0 && Errno != ENOENT) throw new UnixError(Errno, "unlink");
    }

    public static void Sync(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Check(fsync((int)file.SafeFileHandle.DangerousGetHandle()), "fsync");
    }

    /// <summary>The two files read back the same, byte for byte.</summary>
    public static bool SameContent(string a, string b)
    {
        const int Block = 1 << 20;
        using var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        using var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        if (x.Length != y.Length) return false;
        byte[] bx = new byte[Block], by = new byte[Block];
        while (true)
        {
            int nx = x.ReadAtLeast(bx, Block, throwOnEndOfStream: false);
            int ny = y.ReadAtLeast(by, Block, throwOnEndOfStream: false);
            if (nx != ny) return false;
            if (nx == 0) return true;
            if (!bx.AsSpan(0, nx).SequenceEqual(by.AsSpan(0, ny))) return false;
        }
    }

    /// <summary>A new, empty, hidden file in the same folder: a rename between the two never leaves the disk.</summary>
    public static string NewTemp(string path)
    {
        string dir = System.IO.Path.GetDirectoryName(path)!;
        for (int i = 0; ; i++)
        {
            string temp = System.IO.Path.Combine(dir, $"{TempPrefix}{Guid.NewGuid():N}.tmp");
            try
            {
                new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1).Dispose();
                Journal.Note(temp, path);
                return temp;
            }
            catch (IOException) when (i < 3 && File.Exists(temp)) { }
        }
    }

    /// <summary>
    /// Every copy RomRedux starts is written down here before it exists, so one left by a crash or a power cut
    /// can be cleaned away at the next start. The originals are never missing: a copy only ever stands beside one.
    /// </summary>
    public static class Journal
    {
        static readonly object Gate = new();
        static readonly string File = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "RomRedux", "pending.txt");

        public static void Note(string temp, string original)
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File)!);
                using var writer = new StreamWriter(File, append: true, Encoding.UTF8);
                writer.WriteLine($"{temp}\t{original}");
                writer.Flush();
            }
        }

        /// <summary>Written just before the two files change places.</summary>
        public static void Swapping(string temp, string original)
        {
            lock (Gate)
            {
                using var writer = new StreamWriter(File, append: true, Encoding.UTF8);
                writer.WriteLine($"swap\t{temp}\t{original}");
                writer.Flush();
            }
        }

        /// <summary>
        /// Clears what an interrupted run left. A copy that never changed places is RomRedux's own and goes.
        /// After the change the copy beside holds the original's content: it goes too, unless the original was
        /// written to just before the change; then it is newer than the file under the name and takes it back.
        /// (RomRedux's copy always carries the original's modification time as it was read, never a later one.)
        /// Returns what it did, one line per copy.
        /// </summary>
        public static List<string> Recover()
        {
            var done = new List<string>();
            lock (Gate)
            {
                if (!System.IO.File.Exists(File)) return done;
                string[] lines = System.IO.File.ReadAllLines(File);
                var swapped = lines.Where(l => l.StartsWith("swap\t", StringComparison.Ordinal)).Select(l => l.Split('\t')[1]).ToHashSet();
                var waiting = new HashSet<string>(StringComparer.Ordinal);
                foreach (string line in lines)
                {
                    string[] part = line.Split('\t');
                    if (part.Length != 2 || !System.IO.Path.GetFileName(part[0]).StartsWith(TempPrefix, StringComparison.Ordinal)) continue;
                    string temp = part[0], original = part[1];
                    try
                    {
                        if (!Native.Stat(temp, out FileStat t)) continue;
                        // A program still holds it and may write to it yet: settled at a later start, never now.
                        if (Native.HeldOpen(temp))
                        {
                            waiting.Add(temp);
                            done.Add(L.F("bekliyor, bir program açık tutuyor: {0}", temp));
                            continue;
                        }
                        if (swapped.Contains(temp) && Native.Stat(original, out FileStat o) &&
                            (t.ModifySec, t.ModifyNsec).CompareTo((o.ModifySec, o.ModifyNsec)) > 0)
                        {
                            Check(rename(Z(temp), Z(original)), "rename");
                            done.Add(L.F("geri konuldu: {0}", original));
                        }
                        else
                        {
                            Delete(temp);
                            done.Add(L.F("silindi: {0}", temp));
                        }
                    }
                    catch (Exception e) when (e is UnixError or IOException or UnauthorizedAccessException)
                    {
                        done.Add(L.F("bırakıldı ({0}): {1}", e.Message, temp));
                    }
                }
                string[] left = lines.Where(l => l.Split('\t') is var p && p.Length >= 2 && waiting.Contains(p[0] == "swap" ? p[1] : p[0])).ToArray();
                if (left.Length == 0) System.IO.File.Delete(File);
                else System.IO.File.WriteAllLines(File, left, Encoding.UTF8);
            }
            return done;
        }
    }
}
#endif
