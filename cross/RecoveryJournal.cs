#if MAC || LINUX
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RomRedux;

static partial class Unix
{
    // One writer process per journal, shared by that process's parallel file workers.
    // Always write a durable baseline before exchanging names. The file timestamps alone
    // cannot tell which copy was edited, especially when two programs wrote after a swap.
    internal static class Journal
    {
        static readonly object Gate = new();
        static FileStream? owner;
        static int users;
        internal static string? TestFolder { get; set; }
        static string Folder => TestFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify), "RomRedux");
        internal static string Log => Path.Combine(Folder, "pending.txt");

        sealed class Lease : IDisposable
        {
            bool disposed;
            public void Dispose()
            {
                lock (Gate)
                {
                    if (disposed) return;
                    disposed = true;
                    if (--users != 0) return;
                    owner?.Dispose();
                    owner = null;
                }
            }
        }

        public static IDisposable Enter()
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                owner ??= new FileStream(Path.Combine(Folder, "pending.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                users++;
                return new Lease();
            }
        }

        // ctime changes in a rename. These fields survive it. The digest covers the data fork.
        sealed record Baseline(long Size, long Sec, long Nsec, uint Mode, uint Owner, uint Group, uint Flags)
        {
            public static Baseline From(FileStat s) =>
                new(s.Size, s.ModifySec, s.ModifyNsec, s.Mode, s.Owner, s.Group, s.Flags);
        }

        sealed record Entry(string Temp, string Original, string? CopyId, string? SourceId,
            string? Digest = null, Baseline? Copy = null, Baseline? Source = null, bool Swap = false);

        public static void Note(string temp, string original, FileStat copy, FileStat source) =>
            Append(new(temp, original, copy.Identity, source.Identity));

        public static void Swapping(string temp, string original, FileStat copy, FileStat source, string digest) =>
            Append(new(temp, original, copy.Identity, source.Identity, digest, Baseline.From(copy), Baseline.From(source), true));

        static void Append(Entry e)
        {
            // JSON escapes line breaks and tabs in valid Unix file names.
            lock (Gate)
            {
                using var stream = new FileStream(Log, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(e) + "\n"));
                stream.Flush(flushToDisk: true);
            }
        }

        public static List<string> Recover(Engine? protection = null)
        {
            lock (Gate)
            {
                if (owner != null || !File.Exists(Log)) return [];
                protection ??= new Engine();
                var report = new List<string>();
                try
                {
                    using var lease = Enter();
                    if (!File.Exists(Log)) return report;
                    var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
                    var pending = new List<string>();
                    foreach (string line in File.ReadLines(Log))
                    {
                        if (line.Length == 0) continue;
                        Entry? entry = null;
                        if (line[0] == '{')
                        {
                            try { entry = JsonSerializer.Deserialize<Entry>(line); }
                            catch (JsonException) { }
                        }
                        else
                        {
                            string[] parts = line.Split('\t');
                            if (parts.Length is 2 or 4)
                                entry = new(parts[0], parts[1], parts.ElementAtOrDefault(2), parts.ElementAtOrDefault(3));
                            else if (parts is ["swap", var temp, var original] && entries.TryGetValue(temp, out var old)
                                && old.Original == original)
                                entry = old with { Swap = true };
                        }
                        if (entry == null || !ValidNames(entry))
                        {
                            pending.Add(line);
                            report.Add(L.F("bırakıldı ({0}): {1}", L.T("doğrulanamadı"), Log));
                            continue;
                        }
                        entries[entry.Temp] = entry;
                    }

                    foreach (var e in entries.Values)
                    {
                        try
                        {
                            if (SettleEntry(e, report, protection)) continue;
                        }
                        catch (Exception ex) when (ex is UnixError or IOException or UnauthorizedAccessException or ArgumentException)
                        {
                            report.Add(L.F("bırakıldı ({0}): {1}", ex.Message, e.Temp));
                        }
                        pending.Add(JsonSerializer.Serialize(e));
                    }
                    if (pending.Count == 0) File.Delete(Log);
                    else
                    {
                        string fresh = Path.Combine(Folder, $"pending-{Guid.NewGuid():N}.tmp");
                        try
                        {
                            using (var stream = new FileStream(fresh, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            {
                                foreach (string line in pending) stream.Write(Encoding.UTF8.GetBytes(line + "\n"));
                                stream.Flush(flushToDisk: true);
                            }
                            File.Move(fresh, Log, overwrite: true);
                        }
                        finally { File.Delete(fresh); }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    report.Add(L.F("bırakıldı ({0}): {1}", ex.Message, Log));
                }
                return report;
            }
        }

        static bool ValidNames(Entry e) =>
            !string.IsNullOrEmpty(e.Temp) && !string.IsNullOrEmpty(e.Original) &&
            !e.Temp.Contains('\0') && !e.Original.Contains('\0') &&
            Path.IsPathFullyQualified(e.Temp) && Path.IsPathFullyQualified(e.Original) &&
            Path.GetDirectoryName(e.Temp) == Path.GetDirectoryName(e.Original) &&
            Path.GetFileName(e.Temp).StartsWith(TempPrefix, StringComparison.Ordinal) &&
            !Path.GetFileName(e.Original).StartsWith(TempPrefix, StringComparison.Ordinal);

        static bool OriginalBytes(string path, FileStat now, Baseline? before, string digest)
        {
            if (before == null || before != Baseline.From(now)) return false;
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)) == digest;
        }

        // True only when the entry can be forgotten. A conflicting pair stays recoverable.
        static bool SettleEntry(Entry e, List<string> report, Engine protection)
        {
            string temp = e.Temp, path = e.Original;
            bool Leave()
            {
                report.Add(L.F("bırakıldı ({0}): {1}", L.T("doğrulanamadı"), temp));
                return false;
            }
            bool Waiting()
            {
                report.Add(L.F("bekliyor, bir program açık tutuyor: {0}", temp));
                return false;
            }
            if (!Engine.SafePath(Path.GetDirectoryName(temp)!, allowMissing: true)) return Leave();
            if (!Native.Stat(temp, out var t)) return Errno == ENOENT || Leave();
            if (!t.Regular || t.Links != 1 || protection.IsProtected(path) || !Engine.SafePath(path) ||
                !Native.Stat(path, out var o) || !o.Regular || o.Links != 1 || t.SameFile(o)) return Leave();
            bool swapped = e.Swap && t.Identity == e.SourceId && o.Identity == e.CopyId;
            bool prepared = t.Identity == e.CopyId && o.Identity == e.SourceId;
            // Old two-path logs lack the identities needed to authorize a deletion.
            if (!swapped && !prepared) return Leave();
            if (Native.HeldOpen(temp) || Native.HeldOpen(path)) return Waiting();

            bool restore = false;
            if (e.Digest is { Length: 64 } digest)
            {
                bool unchanged = OriginalBytes(temp, t, swapped ? e.Source : e.Copy, digest);
                if (!unchanged)
                {
                    if (!swapped || !OriginalBytes(path, o, e.Copy, digest))
                    {
                        report.Add(L.F("Kopyalar farklı. İkisi de korundu.\nAsıl dosya · {0}\nYanındaki kopya · {1}", path, temp));
                        return false;
                    }
                    restore = true;
                }
            }
            else if (e.Swap && !SameContent(path, temp, out _))
            {
                // Older four-field journals have no baseline. Never guess based on mtime.
                report.Add(L.F("Kopyalar farklı. İkisi de korundu.\nAsıl dosya · {0}\nYanındaki kopya · {1}", path, temp));
                return false;
            }
            if (Native.HeldOpen(temp) || Native.HeldOpen(path)) return Waiting();
            if (!Native.Stat(temp, out var t2) || !t.Untouched(t2) ||
                !Native.Stat(path, out var o2) || !o.Untouched(o2) || !Engine.SafePath(path)) return Leave();
            if (restore)
            {
                // Exchange instead of overwriting: a last-moment change must survive on one of the two names.
                Check(Native.Exchange(temp, path), "exchange");
                if (!Native.Stat(path, out var restored) || !t.Unchanged(restored) ||
                    !Native.Stat(temp, out var discarded) || !o.Unchanged(discarded) ||
                    !OriginalBytes(temp, discarded, e.Copy, e.Digest!) ||
                    Native.HeldOpen(temp) || !Native.Stat(temp, out var final) ||
                    !discarded.Untouched(final) || !Delete(temp, final, verified: true)) return Leave();
                report.Add(L.F("geri konuldu: {0}", path));
            }
            else if (Delete(temp, t, verified: true)) report.Add(L.F("silindi: {0}", temp));
            else return Leave();
            return true;
        }
    }
}
#endif
