using System.Collections.Concurrent;
using System.Text.Json;

namespace RomRedux;

/// <summary>
/// What the protected folders take on the disk, for display only. Asks for names and sizes, never opens contents and
/// changes nothing. A file with several names counts once; links are not followed and another volume is not entered.
/// </summary>
static class FolderSizes
{
    // A size is asked for again when the page is opened this long after the last answer. The answers outlive the
    // window, so that opening RomRedux does not read whole system folders every time.
    static readonly TimeSpan Fresh = TimeSpan.FromDays(1), Kept = TimeSpan.FromDays(30);
    const string FileName = "sizes.json";
    sealed record Answer(string Path, long? Bytes, bool Partial, DateTime When, bool Elevated = false);
    static readonly Lock saving = new();
    static Memory? keeper;
    static readonly EnumerationOptions Entries = new()
    {
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x400000,
    };
    static readonly ConcurrentDictionary<string, (long? Bytes, bool Partial, DateTime When)> known =
        new(StringComparer.FromComparison(Native.PathComparison));
    // What a folder still being read has come to so far; for the page only, never for the totals.
    static readonly ConcurrentDictionary<string, long> counting = new(StringComparer.FromComparison(Native.PathComparison));

    /// <summary>Takes up the answers kept beside this memory and keeps the new ones there.</summary>
    internal static void KeepBeside(Memory memory)
    {
        keeper = memory;
        try
        {
            DateTime now = DateTime.UtcNow;
            foreach (Answer? a in JsonSerializer.Deserialize<Answer?[]>(memory.ReadBeside(FileName) ?? "[]"u8.ToArray()) ?? [])
                // With administrator rights a folder that was only partly readable without them is worth reading again, once.
                if (a is { Path: not null, Bytes: null or >= 0 } && a.When <= now && now - a.When < Kept &&
                    !(a.Partial && !a.Elevated && Environment.IsPrivilegedProcess))
                    known.TryAdd(a.Path, (a.Bytes, a.Partial, a.When));
        }
        catch (JsonException) { }
    }

    static void Save()
    {
        if (keeper is not { } memory) return;
        lock (saving)
            memory.WriteBeside(FileName, JsonSerializer.SerializeToUtf8Bytes(
                known.Select(k => new Answer(k.Key, k.Value.Bytes, k.Value.Partial, k.Value.When, Environment.IsPrivilegedProcess))));
    }

    /// <summary>
    /// "…" until the first count, then the count so far with "…" behind it until the answer is there; "–" where there
    /// is none, "≥" when some of the folder could not be read.
    /// </summary>
    public static string Text(string path) =>
        !known.TryGetValue(path, out var size) ? (counting.TryGetValue(path, out long sofar) ? Fmt.Bytes(sofar) + " …" : "…")
        : size.Bytes is not { } bytes ? "–"
        : (size.Partial ? "≥ " : "") + Fmt.Bytes(bytes);

    public static string[] Pending(IEnumerable<string> paths) =>
        paths.Where(p => !known.TryGetValue(p, out var size) || DateTime.UtcNow - size.When > Fresh).ToArray();

    /// <summary>For the totals an older answer is good enough: only folders never read in this run.</summary>
    public static string[] Unread(IEnumerable<string> paths) => paths.Where(p => !known.ContainsKey(p)).ToArray();

    /// <summary>What these folders take together on one volume; null until every one of them has been read.</summary>
    public static (long Bytes, bool Partial)? Total(IEnumerable<string> paths, string volume)
    {
        long total = 0;
        bool partial = false;
        foreach (string path in SelectionPreview.Roots(paths))
        {
            if (!string.Equals(Native.VolumeOf(path), volume, Native.PathComparison)) continue;
            if (!known.TryGetValue(path, out var size)) return null;
            partial |= size.Partial;
            total += size.Bytes ?? 0;
        }
        return (total, partial);
    }

    /// <summary>
    /// Reports each folder as soon as its size is known, and the count so far about twice a second. The user's folders
    /// are read one after another; the built-in ones, which are large, do not wait for them but go in two lines beside.
    /// </summary>
    public static void Read(string[] paths, Action<string> sofar, Action<string> done, CancellationToken ct)
    {
        foreach (var line in paths.GroupBy(p => Array.IndexOf(Engine.BuiltInProtected, p) is >= 0 and var i ? i % 2 : -1))
        {
            string[] own = [.. line];
            Task.Run(() =>
            {
                foreach (string path in own)
                {
                    if (ct.IsCancellationRequested) return;
                    var (bytes, partial) = Measure(path, ct, count => { counting[path] = count; sofar(path); });
                    counting.TryRemove(path, out _);
                    if (ct.IsCancellationRequested) return;
                    known[path] = (bytes, partial, DateTime.UtcNow);
                    Save(); // at once: the window may close before the other folders are done
                    done(path);
                }
                Ram.Release();
            }, CancellationToken.None);
        }
    }

    internal static (long? Bytes, bool Partial) Measure(string root, CancellationToken ct, Action<long>? sofar)
    {
        // Not files on a disk, or a share that may keep us waiting.
        if (root is "/proc" or "/sys" or "/dev" || root.StartsWith(@"\\", StringComparison.Ordinal)) return (null, false);
        try
        {
            var folder = new DirectoryInfo(root);
            if (!folder.Exists || folder.LinkTarget != null) return (null, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, false); }

#if MAC || LINUX
        ulong? volume = Volume(root);
        var linked = new ConcurrentDictionary<NodeId, byte>();
#else
        var seen = new HashSet<ulong>();
#endif
        long total = 0;
        int unread = 0;
        long told = Environment.TickCount64;
        bool opened = false;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 2) };
        for (List<string> level = [root]; level.Count > 0 && !ct.IsCancellationRequested;)
        {
            var below = new ConcurrentBag<string>();
            Parallel.ForEach(level, options, (dir, state) =>
            {
                try
                {
#if MAC || LINUX
                    foreach (FileSystemInfo entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", Entries))
                    {
                        if (ct.IsCancellationRequested) { state.Stop(); return; }
                        if (entry is not FileInfo file)
                        {
                            if (volume == null || Volume(entry.FullName) == volume) below.Add(entry.FullName);
                            continue;
                        }
                        long disk = Native.Inspect(file.FullName, file.Length, out FileVersion version).OnDisk;
                        if (version.Links <= 1 || linked.TryAdd(version.Id, 0)) Interlocked.Add(ref total, disk);
                        long now = Environment.TickCount64, last = Interlocked.Read(ref told);
                        if (sofar != null && now - last >= 500 && Interlocked.CompareExchange(ref told, now, last) == last)
                            sofar(Interlocked.Read(ref total));
                    }
#else
                    List<Native.Listed> entries = Native.List(dir);
                    lock (seen) entries.RemoveAll(e => (e.Attributes & FileAttributes.Directory) == 0 && !seen.Add(e.Id));
                    foreach (Native.Listed entry in entries)
                    {
                        if (ct.IsCancellationRequested) { state.Stop(); return; }
                        string path = Path.Join(dir, entry.Name);
                        if ((entry.Attributes & FileAttributes.Directory) != 0) { below.Add(path); continue; }
                        // Less room than contents: compressed or sparse. Only the file itself tells what it really takes.
                        Interlocked.Add(ref total, entry.Allocated >= entry.Length ? entry.Length
                            : Native.Inspect(path, entry.Length, out _).OnDisk);
                        long now = Environment.TickCount64, last = Interlocked.Read(ref told);
                        if (sofar != null && now - last >= 500 && Interlocked.CompareExchange(ref told, now, last) == last)
                            sofar(Interlocked.Read(ref total));
                    }
#endif
                    if (dir == root) opened = true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Interlocked.Increment(ref unread); }
            });
            level = [.. below];
        }
        return opened ? (total, unread > 0) : (null, false);
    }

    // On Windows another volume below a folder is a reparse point, which is skipped already.
    static ulong? Volume(string dir) =>
        !OperatingSystem.IsWindows() && Native.Identity(dir, false, out var id, out _, out _) ? id.Volume : null;
}
