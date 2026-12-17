using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;

namespace RomRedux;

// Windows' WOF methods keep the numbers WOF takes; the others name the method of macOS (APFS) and Linux (Btrfs).
public enum Algorithm { Xpress4K = 0, Lzx = 1, Xpress8K = 2, Xpress16K = 3, Lzfse = 100, Zstd = 200, Lzo = 201, Zlib = 202 }

/// <summary>What became of one file in a run.</summary>
enum Outcome { Changed, Skipped, Denied, Failed }

/// <summary>A folder the computer scan found, with what compressing it would likely free.</summary>
public sealed class Suggestion
{
    public string Path { get; set; } = "";
    public long Logical { get; set; }
    public long OnDisk { get; set; }
    public long Compressible { get; set; }
    public long RecentBytes { get; set; }
    public long EstimatedGain { get; set; }
    public int Files { get; set; }
}

/// <summary>A file a run could not compress or open back, and why.</summary>
public sealed record Failure(string Path, string Reason);

/// <summary>What one chosen folder or file looked like before and after a run.</summary>
public sealed class TargetResult
{
    public string Path = "";
    public long Logical, DiskBefore, DiskAfter;
    public int Files, Changed, Skipped, Failed;
    /// <summary>Files that were compressed already when the run looked at them.</summary>
    public int AlreadyCompressed;
    /// <summary>Plain files a compression would take, and their size: on a target compressed before, what has loosened.</summary>
    public int LooseFiles;
    public long Loose;
    /// <summary>Every file counted in <see cref="Failed"/>, in no particular order.</summary>
    public readonly ConcurrentQueue<Failure> Failures = new();
    internal long Delta, ChangedBytes;
}

/// <summary>
/// Measures, compresses and decompresses the chosen folders. One instance per run;
/// the public counters are read by the window's timer while the run is on another thread.
/// </summary>
public sealed class Engine
{
    // Blocked: a file the system says must be left as it is (on a Mac a hard link, a clone or a file in iCloud).
    readonly record struct Item(string Path, long Length, long OnDisk, int Target, bool Compressed, bool Blocked);

    /// <summary>The reason given for a file the system would not let this user change.</summary>
    public static readonly string DeniedReason = L.N("erişim reddedildi");

    const int ClusterSize = Native.ClusterSize;
    const long DecompressReserve = 512L << 20;
    const int MaxErrors = 20;
    const int SampleCount = 40;
    const int SampleBytes = 256 * 1024;
    const int SampleBlock = Native.ChunkSize;
    const int RecentDays = 14;

    // Links are not followed, and files that live in the cloud are left there: reading one would download it.
    static readonly EnumerationOptions Flat = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x400000,
    };

    // Already packed by their own format: the attempt costs time and the system refuses it anyway.
    // Video and music are left alone whatever their format, unpacked sound such as .wav included.
    static readonly HashSet<string> PoorExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".gz", ".bz2", ".xz", ".zst", ".cab", ".lz4",
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".m4v", ".bik", ".bk2",
        ".mpg", ".mpeg", ".flv", ".m2ts", ".mts", ".3gp", ".vob", ".ogv", ".divx", ".asf",
        ".mp3", ".ogg", ".flac", ".aac", ".m4a", ".opus", ".wma",
        ".wav", ".m4b", ".aiff", ".aif", ".ape", ".wv", ".mka", ".ac3", ".dts", ".amr",
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".avif",
    };

    // ".ts" is a video stream when it is large and TypeScript source when it is small.
    const long VideoTsBytes = 16L << 20;

    /// <summary>Folders no run ever enters, whatever the user picks.</summary>
    public static readonly string[] BuiltInProtected = Native.BuiltInProtected.Select(Normalize).ToArray();

    readonly string[] protectedPaths;
    readonly int threads = Math.Max(1, Environment.ProcessorCount - 2);

    public volatile string Phase = "";
    public volatile string CurrentFile = "";
    public volatile bool Working;
    public volatile bool Cancelled;
    public long TotalBytes, DoneBytes;
    public int TotalFiles, DoneFiles, ScannedFiles, AccessDenied;
    public readonly ConcurrentQueue<string> Errors = new();
    public readonly Stopwatch Work = new();

    // Pause: the threads finish the file in hand and wait before the next one; Stop still works while paused.
    readonly ManualResetEventSlim go = new(true);
    readonly Stopwatch pausedFor = new();
    readonly object pauseLock = new();
    bool inRun;

    public bool Paused => !go.IsSet;

    /// <summary>How long the run stood paused, to leave out of its duration.</summary>
    public TimeSpan PausedTime => pausedFor.Elapsed;

    public void Pause()
    {
        lock (pauseLock)
        {
            if (!go.IsSet || !inRun) return;
            go.Reset();
            Work.Stop();
            pausedFor.Start();
        }
    }

    public void Resume()
    {
        lock (pauseLock)
        {
            if (go.IsSet) return;
            pausedFor.Stop();
            if (inRun) Work.Start();
            go.Set();
        }
    }

    /// <summary>A scanned folder is offered only when its estimated gain reaches this many bytes.</summary>
    public long MinGain = 200L << 20;

    public Engine(IEnumerable<string>? excluded = null)
    {
        protectedPaths = BuiltInProtected.Concat((excluded ?? []).Select(Normalize)).ToArray();
    }

    static readonly char Separator = System.IO.Path.DirectorySeparatorChar;

    /// <summary>The full path without a closing separator; the root of a Unix disk stays "/".</summary>
    public static string Normalize(string path)
    {
        string trimmed = System.IO.Path.GetFullPath(path).TrimEnd(Separator);
        return trimmed.Length == 0 ? Separator.ToString() : trimmed;
    }

    public bool IsProtected(string path)
    {
        string full = Normalize(path);
        string name = System.IO.Path.GetFileName(full);
        if (Native.IsProtectedName(name)) return true;
        foreach (string p in protectedPaths)
        {
            if (full.StartsWith(p, Native.PathComparison) && (full.Length == p.Length || full[p.Length] == Separator || p.EndsWith(Separator))) return true;
        }
        return false;
    }

    /// <summary>
    /// Programs running from inside the targets, by name, each once. Their files are open or about to be
    /// written; the window asks before it starts. Programs this user may not look into are not seen.
    /// </summary>
    public static List<string> RunningFrom(IReadOnlyList<string> targets)
    {
        string[] roots = targets.Select(Normalize).ToArray();
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        int self = Environment.ProcessId;
        foreach (Process p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == self || p.MainModule?.FileName is not { } exe) continue;
                    string full = Normalize(exe);
                    if (roots.Any(r => full.StartsWith(r, Native.PathComparison) &&
                                       (full.Length == r.Length || full[r.Length] == Separator || r.EndsWith(Separator))))
                        names.Add(p.ProcessName);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException) { }
            }
        }
        return names.ToList();
    }

    public List<TargetResult> Measure(IReadOnlyList<string> targets, CancellationToken ct) => Scan(targets, ct).Results;

    public List<TargetResult> Compress(IReadOnlyList<string> targets, Algorithm algorithm, CancellationToken ct)
    {
        var (results, items) = Scan(targets, ct);
        var work = new List<Item>();
        foreach (Item i in items)
        {
            if (!i.Blocked && Worth(i.Path, i.Length, i.Compressed)) work.Add(i); else results[i.Target].Skipped++;
        }
        Run(L.N("Sıkıştırılıyor"), work, results, ct, i => Native.CompressFile(i.Path, algorithm));
        return results;
    }

    /// <exception cref="InvalidOperationException">The drive has no room for the plain files.</exception>
    public List<TargetResult> Decompress(IReadOnlyList<string> targets, CancellationToken ct)
    {
        var (results, items) = Scan(targets, ct);
        var work = new List<Item>();
        foreach (Item i in items)
        {
            if (i.Compressed && !i.Blocked) work.Add(i); else results[i.Target].Skipped++;
        }
        foreach (var drive in work.GroupBy(i => Native.VolumeOf(i.Path), StringComparer.FromComparison(Native.PathComparison)))
        {
            long need = drive.Sum(i => i.Length - i.OnDisk);
            long free = new DriveInfo(drive.Key).AvailableFreeSpace;
            if (need + DecompressReserve > free)
                throw new InvalidOperationException(
                    L.F("Geri açmak için {0} sürücüsünde yer yok: {1} gerekiyor, {2} boş.", drive.Key.TrimEnd('\\'), Fmt.Bytes(need), Fmt.Bytes(free)));
        }
        Run(L.N("Geri açılıyor"), work, results, ct, i => Native.DecompressFile(i.Path));
        return results;
    }

    /// <summary>
    /// Looks through the computer (on Windows its fixed NTFS drives; or only <paramref name="startFolders"/>) and
    /// returns the folders worth compressing, largest estimated gain first. Reads files, changes none.
    /// The gain is an estimate: pieces of a size-weighted sample of files are compressed in memory.
    /// </summary>
    public List<Suggestion> Suggest(CancellationToken ct, IReadOnlyList<string>? startFolders = null)
    {
        Phase = L.N("Klasörler bulunuyor");
        var open = new Stack<string>();
        if (startFolders != null)
        {
            foreach (string folder in startFolders) open.Push(folder);
        }
        else
        {
            foreach (string root in Native.ScanRoots()) open.Push(root);
        }

        var roots = new List<string>();
        while (open.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string dir = open.Pop();
            try
            {
                foreach (DirectoryInfo d in new DirectoryInfo(dir).EnumerateDirectories("*", Flat))
                {
                    if (IsProtected(d.FullName) || Native.IsNeverSuggested(d.FullName)) continue;
                    if (Native.IsContainer(Normalize(d.FullName))) open.Push(d.FullName); else roots.Add(d.FullName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }

        Phase = L.N("Taranıyor");
        var options = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = ct };
        var scanned = new ConcurrentBag<(Suggestion Folder, List<(string Path, long Length)> Samples)>();
        Parallel.ForEach(roots, options, root =>
        {
            var folder = new Suggestion { Path = root };
            var samples = new PriorityQueue<(string Path, long Length), double>();
            DateTime recent = DateTime.UtcNow.AddDays(-RecentDays);
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string dir = stack.Pop();
                CurrentFile = dir;
                try
                {
                    var info = new DirectoryInfo(dir);
                    foreach (FileInfo f in info.EnumerateFiles("*", Flat))
                    {
                        long length;
                        try { length = f.Length; }
                        catch (IOException) { continue; }
                        var (onDisk, compressed, blocked) = Native.Probe(f.FullName, length);
                        folder.Files++;
                        folder.Logical += length;
                        folder.OnDisk += onDisk;
                        if (f.LastWriteTimeUtc > recent) folder.RecentBytes += length;
                        Interlocked.Increment(ref ScannedFiles);
                        // A blocked file is not even read: on a Mac it may live in iCloud and reading would download it.
                        if (blocked || !Worth(f.FullName, length, compressed)) continue;
                        folder.Compressible += length;

                        // Keeps SampleCount files, each with a chance in proportion to its size.
                        double key = Math.Log(Random.Shared.NextDouble()) / length;
                        if (samples.Count < SampleCount) samples.Enqueue((f.FullName, length), key);
                        else if (samples.TryPeek(out _, out double lowest) && key > lowest) samples.EnqueueDequeue((f.FullName, length), key);
                    }
                    foreach (DirectoryInfo d in info.EnumerateDirectories("*", Flat))
                    {
                        if (!IsProtected(d.FullName)) stack.Push(d.FullName);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
            if (folder.Compressible >= MinGain) scanned.Add((folder, samples.UnorderedItems.Select(s => s.Element).ToList()));
        });

        Phase = L.N("Kazanç tahmin ediliyor");
        var worthIt = new ConcurrentBag<Suggestion>();
        Parallel.ForEach(scanned, options, pair =>
        {
            CurrentFile = pair.Folder.Path;
            pair.Folder.EstimatedGain = (long)(pair.Folder.Compressible * SavingFraction(pair.Samples));
            if (pair.Folder.EstimatedGain >= MinGain) worthIt.Add(pair.Folder);
        });
        return worthIt.OrderByDescending(s => s.EstimatedGain).ToList();
    }

    static bool Worth(string path, long length, bool compressed)
    {
        if (length <= ClusterSize || compressed) return false;
        string extension = System.IO.Path.GetExtension(path);
        if (length > VideoTsBytes && extension.Equals(".ts", StringComparison.OrdinalIgnoreCase)) return false;
        return !PoorExtensions.Contains(extension);
    }

    /// <summary>The share of the sampled files' bytes that compression would give back, 0 to 1.</summary>
    static double SavingFraction(List<(string Path, long Length)> samples)
    {
        static long Clusters(double bytes) => (long)Math.Ceiling(bytes / ClusterSize) * ClusterSize;

        var buffer = new byte[SampleBytes];
        using var packed = new MemoryStream();
        double sum = 0;
        int count = 0;
        foreach (var (path, length) in samples)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
                int want = (int)Math.Min(SampleBytes, length);
                file.Position = length > want ? Random.Shared.NextInt64(0, (length - want) / SampleBlock + 1) * SampleBlock : 0;
                int read = file.ReadAtLeast(buffer.AsSpan(0, want), want, throwOnEndOfStream: false);
                if (read == 0) continue;

                // The system compresses a file in independent blocks, so the sample is packed the same way.
                long small = 0;
                for (int at = 0; at < read; at += SampleBlock)
                {
                    int size = Math.Min(SampleBlock, read - at);
                    packed.SetLength(0);
                    using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(buffer, at, size);
                    small += Math.Min(size, packed.Length);
                }

                // A file frees space only in whole clusters, which matters for folders of many small files.
                double ratio = (double)small / read;
                double saved = Clusters(length) - Clusters(length * ratio);
                sum += Math.Clamp(saved / length, 0, 1);
                count++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return count == 0 ? 0 : sum / count;
    }

    (List<TargetResult> Results, List<Item> Items) Scan(IReadOnlyList<string> targets, CancellationToken ct)
    {
        Phase = L.N("Taranıyor");
        var results = new List<TargetResult>();
        var items = new List<Item>();
        for (int t = 0; t < targets.Count; t++)
        {
            var r = new TargetResult { Path = targets[t] };
            results.Add(r);
            if (IsProtected(targets[t])) continue;
            if (File.Exists(targets[t]))
            {
                Add(new FileInfo(targets[t]), t, r, items);
                continue;
            }
            var stack = new Stack<string>();
            stack.Push(targets[t]);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string dir = stack.Pop();
                try
                {
                    var info = new DirectoryInfo(dir);
                    foreach (FileInfo f in info.EnumerateFiles("*", Flat)) Add(f, t, r, items);
                    foreach (DirectoryInfo d in info.EnumerateDirectories("*", Flat))
                    {
                        if (!IsProtected(d.FullName)) stack.Push(d.FullName);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // The folder went away or cannot be opened: nothing in it is counted or touched.
                }
            }
        }
        foreach (TargetResult r in results) r.DiskAfter = r.DiskBefore;
        return (results, items);
    }

    void Add(FileInfo file, int target, TargetResult r, List<Item> items)
    {
        long length;
        try { length = file.Length; }
        catch (IOException) { return; }
        var (onDisk, compressed, blocked) = Native.Probe(file.FullName, length);
        r.Files++;
        r.Logical += length;
        r.DiskBefore += onDisk;
        if (compressed) r.AlreadyCompressed++;
        else if (!blocked && Worth(file.FullName, length, compressed))
        {
            r.LooseFiles++;
            r.Loose += length;
        }
        items.Add(new Item(file.FullName, length, onDisk, target, compressed, blocked));
        ScannedFiles++;
    }

    void Run(string phase, List<Item> work, List<TargetResult> results, CancellationToken ct, Func<Item, (Outcome, string?)> op)
    {
        TotalBytes = work.Sum(i => i.Length);
        TotalFiles = work.Count;
        Phase = phase;
        Working = true;
        lock (pauseLock) inRun = true;
        Work.Restart();

        // Where the system cannot tell a file's own new size (Linux), the gain is what the disks gained.
        var comparer = StringComparer.FromComparison(Native.PathComparison);
        Dictionary<string, long>? freeBefore = Native.PerFileSizes ? null
            : work.Select(i => Native.VolumeOf(i.Path)).Distinct(comparer).ToDictionary(v => v, FreeSpace, comparer);

        // The run should not make the rest of the computer crawl.
        using var me = Process.GetCurrentProcess();
        ProcessPriorityClass before = me.PriorityClass;
        try { me.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }

        try
        {
            Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = ct }, item =>
            {
                go.Wait(ct);
                CurrentFile = item.Path;
                TargetResult r = results[item.Target];
                Outcome outcome;
                string? reason;
                try { (outcome, reason) = op(item); }
                catch (UnauthorizedAccessException) { (outcome, reason) = (Outcome.Denied, DeniedReason); }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { (outcome, reason) = (Outcome.Failed, L.N("artık yok")); }
                catch (IOException) { (outcome, reason) = (Outcome.Failed, L.N("kullanımda")); }

                switch (outcome)
                {
                    case Outcome.Changed: Interlocked.Increment(ref r.Changed); break;
                    case Outcome.Skipped: Interlocked.Increment(ref r.Skipped); break;
                    case Outcome.Denied:
                        Interlocked.Increment(ref AccessDenied);
                        Interlocked.Increment(ref r.Failed);
                        break;
                    default: Interlocked.Increment(ref r.Failed); break;
                }
                if (reason != null)
                {
                    r.Failures.Enqueue(new Failure(item.Path, reason));
                    if (Errors.Count < MaxErrors) Errors.Enqueue($"{item.Path}: {L.Reason(reason)}");
                }
                if (outcome == Outcome.Changed)
                {
                    Interlocked.Add(ref r.ChangedBytes, item.Length);
                    if (Native.PerFileSizes) Interlocked.Add(ref r.Delta, Native.SizeOnDisk(item.Path, item.OnDisk) - item.OnDisk);
                }
                Interlocked.Add(ref DoneBytes, item.Length);
                Interlocked.Increment(ref DoneFiles);
            });
        }
        catch (OperationCanceledException)
        {
            // Each file is finished or untouched; what was done stays and is reported.
            Cancelled = true;
        }
        finally
        {
            try { me.PriorityClass = before; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            lock (pauseLock)
            {
                inRun = false;
                pausedFor.Stop();
                go.Set();
            }
            Work.Stop();
            if (freeBefore != null) ShareFreed(freeBefore, results);
            foreach (TargetResult r in results) r.DiskAfter = r.DiskBefore + r.Delta;
        }
    }

    /// <summary>Gives each target its part of what its disk gained, by the bytes the run changed in it.</summary>
    static void ShareFreed(Dictionary<string, long> freeBefore, List<TargetResult> results)
    {
        foreach (var (volume, before) in freeBefore)
        {
            Native.Flush(volume);
            long gained = FreeSpace(volume) - before;
            var here = results.Where(r => r.ChangedBytes > 0 && Native.VolumeOf(r.Path) == volume).ToList();
            long changed = here.Sum(r => r.ChangedBytes);
            foreach (TargetResult r in here) r.Delta = -(long)((double)gained * r.ChangedBytes / changed);
        }
    }

    static long FreeSpace(string volume)
    {
        try { return new DriveInfo(volume).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return 0; }
    }
}
