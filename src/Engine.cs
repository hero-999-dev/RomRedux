using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;

namespace RomRedux;

// Windows' WOF methods keep the numbers WOF takes; the others name the method of macOS (APFS) and Linux (Btrfs).
public enum Algorithm { Xpress4K = 0, Lzx = 1, Xpress8K = 2, Xpress16K = 3, Lzfse = 100, Zstd = 200, Lzo = 201, Zlib = 202 }

/// <summary>What became of one file in a run.</summary>
enum Outcome { Changed, Skipped, Denied, Failed }

/// <summary>One bounded wait budget per file, only for transient contention before a change.</summary>
struct BusyRetry
{
    int attempt;

    public bool Wait(CancellationToken ct)
    {
        ReadOnlySpan<int> delays = [100, 200, 400, 800];
        ct.ThrowIfCancellationRequested();
        if (attempt == delays.Length) return false;
        ct.WaitHandle.WaitOne(delays[attempt++]);
        ct.ThrowIfCancellationRequested();
        return true;
    }
}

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
    /// <summary>Additional space a compression might free. Null when no reliable sample is available.</summary>
    public long? EstimatedGain;
    public bool Unavailable;
    public bool ReusedEstimate { get; internal set; }
    internal Measurement? Reading;
    internal FileActivity? Activity;
    internal string? Scope;
    internal int? PackedAfter(bool compress) =>
        Unavailable ? null : Math.Clamp(AlreadyCompressed + (compress ? Changed : -Changed), 0, Files);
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
    readonly record struct Item(string Path, long Length, long OnDisk, int Target, bool Compressed, bool Blocked,
        FileVersion Version);

    /// <summary>The reason given for a file the system would not let this user change.</summary>
    public static readonly string DeniedReason = L.N("erişim reddedildi");

    const int ClusterSize = Native.ClusterSize;
    internal const long DecompressReserve = 512L << 20;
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
    static readonly HashSet<string> PoorExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".gz", ".bz2", ".xz", ".zst", ".cab", ".lz4",
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".avif",
    };

    // The media rule applies in both directions. A rename must not make a compressed
    // audio or video file eligible for restoration. Other packed formats can still be restored.
    static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m4p", ".mxf", ".midi", ".mid", ".au", ".caf", ".aifc", ".alac", ".m2t", ".mpe", ".3g2",
        ".mp2", ".mpa", ".m4r", ".oga", ".spx", ".weba", ".snd", ".dsf", ".dff", ".tta", ".ra",
        ".mpv", ".m1v", ".m2v", ".mpv2", ".m2p", ".ogm", ".rm", ".rmvb", ".f4v", ".qt", ".dv",
        ".m4s", ".hevc", ".h264", ".h265", ".av1", ".yuv", ".vcd", ".thp", ".smk",
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".m4v", ".bik", ".bk2",
        ".mpg", ".mpeg", ".flv", ".m2ts", ".mts", ".3gp", ".vob", ".ogv", ".divx", ".asf",
        ".mp3", ".ogg", ".flac", ".aac", ".m4a", ".opus", ".wma",
        ".wav", ".m4b", ".aiff", ".aif", ".ape", ".wv", ".mka", ".ac3", ".dts", ".amr",
    };

    // ".ts" is a video stream when it is large and TypeScript source when it is small.
    const long VideoTsBytes = 16L << 20;

    /// <summary>Folders no run ever enters, whatever the user picks.</summary>
    public static readonly string[] BuiltInProtected = Native.BuiltInProtected.Select(Normalize).ToArray();

    readonly Protection protection;
    readonly int threads = Math.Max(1, Environment.ProcessorCount - 2);

    public volatile string Phase = "";
    public volatile string CurrentFile = "";
    public volatile bool Working;
    public volatile bool Cancelled;
    public long TotalBytes, DoneBytes;
    public int TotalFiles, DoneFiles, ScannedFiles, AccessDenied;
    internal long ScannedBytes, PriorFiles;
    internal int TotalTargets, FinishedTargets;
    internal volatile bool EstimatingBatch;
    internal readonly Stopwatch ReadingTime = new();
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

    public Engine(IEnumerable<string>? excluded = null) : this(excluded, null, false) { }

    internal Engine(IEnumerable<string>? excluded, IReadOnlyDictionary<string, NodeId[]>? remembered, bool blocked) =>
        protection = new Protection(excluded, remembered, blocked);

    static readonly char Separator = System.IO.Path.DirectorySeparatorChar;

    /// <summary>The full path without a closing separator; the root of a Unix disk stays "/".</summary>
    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // EnumerateFiles can skip a link, but it does not inspect the parents of a manually supplied path.
    // Walk from the root, never through an unchecked ancestor. Recheck before reading a sample or writing.
    internal static bool SafePath(string path, bool allowMissing = false)
    {
        try
        {
            string full = Normalize(path);
            if (OperatingSystem.IsWindows() && full.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            int root = Path.GetPathRoot(full)!.Length;
            for (int end = root; ; )
            {
                string item = full[..end];
                if (Native.IsProtectedName(Path.GetFileName(item))) return false;
                FileAttributes attributes = File.GetAttributes(item);
                if ((attributes & Flat.AttributesToSkip) != 0) return false;
                if (end == full.Length) return true;
                if ((attributes & FileAttributes.Directory) == 0) return false;
                end = full.IndexOf(Separator, end == root ? root : end + 1);
                if (end < 0) end = full.Length;
            }
        }
        catch (Exception e) when (allowMissing && e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or System.Security.SecurityException) { return false; }
    }

    public bool IsProtected(string path) => protection.Denies(path, allowMissing: true);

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

    public List<TargetResult> Measure(IReadOnlyList<string> targets, CancellationToken ct) => Scan(targets, ct, collect: false).Results;

    /// <summary>One read-only pass for the selection. Unlike the full-drive scan, small targets count too.</summary>
    public List<TargetResult> Preview(IReadOnlyList<string> targets, CancellationToken ct) =>
        Scan(targets, ct, collect: false, preview: true).Results;

    // Only the selection preview may reuse a gain estimate. Measure (including
    // the weekly worker), Compress and Decompress always use a fresh inventory.
    internal List<TargetResult> PreviewSelection(IReadOnlyList<string> targets, CancellationToken ct,
        IReadOnlyDictionary<string, Measurement> previous) =>
        Scan(targets, ct, collect: false, preview: true, previous: previous).Results;

    public List<TargetResult> Compress(IReadOnlyList<string> targets, Algorithm algorithm, CancellationToken ct)
    {
        var (results, items) = Scan(targets, ct);
        var work = new List<Item>();
        foreach (Item i in items)
        {
            if (!i.Blocked && Worth(i.Path, i.Length, i.Compressed)) work.Add(i); else results[i.Target].Skipped++;
        }
        Run(L.N("Sıkıştırılıyor"), work, results, ct, i => Native.CompressFile(i.Path, algorithm, ct, i.Version, protection));
        return results;
    }

    // Keep diagnostics on the same protected, metadata-only path as Measure. History never supplies a work list.
    internal List<TargetResult> Review(IReadOnlyList<string> targets, CancellationToken ct,
        IReadOnlyDictionary<string, DateTime> since) =>
        Scan(targets, ct, collect: false, since: since).Results;

    /// <exception cref="InvalidOperationException">The drive has no room for the plain files.</exception>
    public List<TargetResult> Decompress(IReadOnlyList<string> targets, CancellationToken ct) =>
        Decompress(targets, ct, preview: false);

    // At peak occupancy the old extents of all concurrent rewrites are still allocated.
    // Btrfs statx does not give a reliable credit for them. WOF restores in place.
    internal static (long Need, int Workers) RestorePlan(IEnumerable<(long Length, long OnDisk)> files,
        long free, int workers, bool rewrite, bool knownAllocation)
    {
        long needed = DecompressReserve;
        var retained = new PriorityQueue<long, long>();
        static long Plus(long a, long b) => b > long.MaxValue - a ? long.MaxValue : a + b;
        foreach (var (length, allocated) in files)
        {
            long plain = Plus(length, (ClusterSize - length % ClusterSize) % ClusterSize);
            long old = knownAllocation ? Math.Min(plain, Math.Max(0, allocated)) : 0;
            needed = Plus(needed, plain - old);
            if (!rewrite || old == 0) continue;
            if (retained.Count < workers) retained.Enqueue(old, old);
            else retained.EnqueueDequeue(old, old);
        }
        // A tight APFS disk may still be safe with fewer concurrent copies.
        int count = 0;
        foreach (long bytes in retained.UnorderedItems.Select(x => x.Element).OrderDescending())
        {
            long peak = Plus(needed, bytes);
            if (count > 0 && peak > free) return (needed, count);
            needed = peak;
            count++;
        }
        return (needed, workers);
    }

    internal List<TargetResult> Decompress(IReadOnlyList<string> targets, CancellationToken ct, bool preview)
    {
        var (results, items) = Scan(targets, ct);
        var work = new List<Item>();
        foreach (Item i in items)
        {
            if (i.Compressed && !i.Blocked && !Media(i.Path, i.Length)) work.Add(i); else results[i.Target].Skipped++;
        }
        int workers = threads;
        foreach (var drive in work.GroupBy(i => Native.VolumeOf(i.Path), StringComparer.FromComparison(Native.PathComparison)))
        {
            long free = new DriveInfo(drive.Key).AvailableFreeSpace;
            var (need, parallel) = RestorePlan(drive.Select(i => (i.Length, i.OnDisk)), free, workers,
                !OperatingSystem.IsWindows(), Native.PerFileSizes);
            workers = Math.Min(workers, parallel);
            if (need > free)
                throw new InvalidOperationException(
                    L.F("Geri açmak için {0} sürücüsünde yer yok: {1} gerekiyor, {2} boş.", drive.Key.TrimEnd('\\'), Fmt.Bytes(need), Fmt.Bytes(free)));
        }
        Run(L.N("Geri açılıyor"), work, results, ct, i => Native.DecompressFile(i.Path, ct, i.Version, protection), opening: true, workers);
        if (preview && !Cancelled)
        {
            // Reuse the inventory, including files that were already plain. A late stop can skip
            // this optional estimate, but must not discard the completed operation or its report.
            FinishedTargets = 0;
            PriorFiles = 0;
            ReadingTime.Restart();
            EstimatingBatch = true;
            Phase = L.N("Kazanç tahmin ediliyor");
            Working = false;
            try
            {
                var samples = results.Select(_ => new GainSample(protection)).ToArray();
                foreach (Item i in items)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!i.Blocked && Worth(i.Path, i.Length, compressed: false)) samples[i.Target].Add(i.Path, i.Length);
                }
                for (int i = 0; i < results.Count; i++)
                {
                    TargetResult r = results[i];
                    CurrentFile = r.Path;
                    FinishedTargets = i;
                    if (r.Failed == 0 && !r.Unavailable && r.Changed == r.AlreadyCompressed)
                        r.EstimatedGain = samples[i].Estimate(ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            finally { ReadingTime.Stop(); }
            FinishedTargets = targets.Count;
        }
        return results;
    }

    /// <summary>
    /// Looks through the computer (on Windows its fixed NTFS drives; or only <paramref name="startFolders"/>) and
    /// returns the folders worth compressing, largest estimated gain first. Reads files, changes none.
    /// The gain is an estimate: pieces of a size-weighted sample of files are compressed in memory.
    /// </summary>
    public List<Suggestion> Suggest(CancellationToken ct, IReadOnlyList<string>? startFolders = null)
    {
        StartReading(0);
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
            if (protection.Denies(dir)) continue;
            try
            {
                foreach (DirectoryInfo d in new DirectoryInfo(dir).EnumerateDirectories("*", Flat))
                {
                    if (protection.Denies(d.FullName) || Native.IsNeverSuggested(d.FullName)) continue;
                    if (Native.IsContainer(Normalize(d.FullName))) open.Push(d.FullName); else roots.Add(d.FullName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }

        Phase = L.N("Taranıyor");
        TotalTargets = roots.Count;
        var options = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = ct };
        var scanned = new ConcurrentBag<(Suggestion Folder, GainSample Sample)>();
        Parallel.ForEach(roots, options, root =>
        {
            var folder = new Suggestion { Path = root };
            var sample = new GainSample(protection);
            DateTime recent = DateTime.UtcNow.AddDays(-RecentDays);
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string dir = stack.Pop();
                if (protection.Denies(dir)) continue;
                CurrentFile = dir;
                try
                {
                    var info = new DirectoryInfo(dir);
                    foreach (FileInfo f in info.EnumerateFiles("*", Flat))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (protection.ByName(f.FullName)) continue;
                        long length;
                        try { length = f.Length; }
                        catch (IOException) { continue; }
                        var (onDisk, compressed, blocked) = Native.Inspect(f.FullName, length, out var version);
                        if (protection.ByFileId(version.Id)) continue;
                        folder.Files++;
                        folder.Logical += length;
                        folder.OnDisk += onDisk;
                        if (f.LastWriteTimeUtc > recent) folder.RecentBytes += length;
                        Interlocked.Increment(ref ScannedFiles);
                        Interlocked.Add(ref ScannedBytes, length);
                        // A blocked file is not even read: on a Mac it may live in iCloud and reading would download it.
                        if (blocked || !Worth(f.FullName, length, compressed)) continue;
                        folder.Compressible += length;

                        sample.Add(f.FullName, length);
                    }
                    foreach (DirectoryInfo d in info.EnumerateDirectories("*", Flat))
                    {
                        if (!protection.ByName(d.FullName)) stack.Push(d.FullName);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
            if (folder.Compressible >= MinGain) scanned.Add((folder, sample));
            Interlocked.Increment(ref FinishedTargets);
        });

        TotalTargets = scanned.Count;
        FinishedTargets = 0;
        EstimatingBatch = true;
        ReadingTime.Restart();
        Phase = L.N("Kazanç tahmin ediliyor");
        var worthIt = new ConcurrentBag<Suggestion>();
        Parallel.ForEach(scanned, options, pair =>
        {
            CurrentFile = pair.Folder.Path;
            pair.Folder.EstimatedGain = pair.Sample.Estimate(ct) ?? 0;
            if (pair.Folder.EstimatedGain >= MinGain) worthIt.Add(pair.Folder);
            Interlocked.Increment(ref FinishedTargets);
        });
        ReadingTime.Stop();
        return worthIt.OrderByDescending(s => s.EstimatedGain).ToList();
    }

    static bool Media(string path, long length)
    {
        string extension = Path.GetExtension(path);
        return MediaExtensions.Contains(extension) ||
            (length > VideoTsBytes && extension.Equals(".ts", StringComparison.OrdinalIgnoreCase));
    }

    static bool Worth(string path, long length, bool compressed) =>
        length > ClusterSize && !compressed && !Media(path, length) && !PoorExtensions.Contains(Path.GetExtension(path));

    // Both ways of adding a target use the same size-weighted sample, bounded independently of folder size.
    sealed class GainSample(Protection protection)
    {
        readonly PriorityQueue<(string Path, long Length), double> files = new();
        long eligible;

        public void Add(string path, long length)
        {
            eligible += length;
            double key = Math.Log(Random.Shared.NextDouble()) / length;
            if (files.Count < SampleCount) files.Enqueue((path, length), key);
            else if (files.TryPeek(out _, out double lowest) && key > lowest) files.EnqueueDequeue((path, length), key);
        }

        public long? Estimate(CancellationToken ct)
        {
            if (eligible == 0) return 0;
            double? fraction = SavingFraction(files.UnorderedItems.Select(s => s.Element), ct, protection);
            return fraction.HasValue ? (long)(eligible * fraction.Value) : null;
        }
    }

    /// <summary>The share compression would give back, or null if none of the samples could be read.</summary>
    static double? SavingFraction(IEnumerable<(string Path, long Length)> samples, CancellationToken ct, Protection protection)
    {
        static long Clusters(double bytes) => (long)Math.Ceiling(bytes / ClusterSize) * ClusterSize;

        var buffer = new byte[SampleBytes];
        using var packed = new MemoryStream();
        double sum = 0;
        int count = 0;
        foreach (var (path, length) in samples)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (protection.Denies(path) || Native.Probe(path, length).Blocked) continue;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
                if (file.Length != length) continue;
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
        return count == 0 ? null : sum / count;
    }

    void StartReading(int targets)
    {
        Working = EstimatingBatch = false;
        ScannedBytes = PriorFiles = 0;
        ScannedFiles = FinishedTargets = 0;
        TotalTargets = targets;
        CurrentFile = "";
        ReadingTime.Restart();
    }

    (List<TargetResult> Results, List<Item> Items) Scan(IReadOnlyList<string> targets, CancellationToken ct,
        bool collect = true, bool preview = false, IReadOnlyDictionary<string, Measurement>? previous = null,
        IReadOnlyDictionary<string, DateTime>? since = null)
    {
        StartReading(targets.Count);
        if (previous != null && targets.All(t => previous.TryGetValue(t, out var item) && item.Valid(DateTime.UtcNow)))
            PriorFiles = targets.Sum(t => (long)previous[t].Files);
        var results = new List<TargetResult>();
        var items = new List<Item>();
        for (int t = 0; t < targets.Count; t++)
        {
            ct.ThrowIfCancellationRequested();
            Phase = L.N("Taranıyor");
            FinishedTargets = t;
            CurrentFile = targets[t];
            var r = new TargetResult { Path = targets[t] };
            results.Add(r);
            if (protection.Denies(r.Path)) { r.Unavailable = true; continue; }
            // Flat applies to enumerated children only. A directly dropped placeholder or link must
            // not be opened for sampling either.
            FileAttributes attributes;
            try { attributes = File.GetAttributes(r.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                r.Unavailable = true;
                continue;
            }
            if ((attributes & Flat.AttributesToSkip) != 0) { r.Unavailable = true; continue; }
            if (since != null && since.TryGetValue(r.Path, out var when)) r.Activity = new FileActivity(when);
            if (collect || since != null) r.Scope = protection.Scope(r.Path, attributes);
            GainSample? sample = preview ? new(protection) : null;
            using var scan = previous != null ? new MeasurementScan(r.Path) : null;
            void Include(FileInfo file)
            {
                ct.ThrowIfCancellationRequested();
                if (!protection.ByName(file.FullName)) Add(file, t, r, collect ? items : null, sample, scan);
            }
            var stack = new Stack<string>();
            if ((attributes & FileAttributes.Directory) == 0) Include(new FileInfo(r.Path));
            else stack.Push(r.Path);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string dir = stack.Pop();
                if (protection.Denies(dir))
                {
                    if (dir == r.Path) r.Unavailable = true;
                    continue;
                }
                CurrentFile = dir;
                try
                {
                    var info = new DirectoryInfo(dir);
                    foreach (FileInfo f in info.EnumerateFiles("*", Flat)) Include(f);
                    foreach (DirectoryInfo d in info.EnumerateDirectories("*", Flat))
                    {
                        if (!protection.ByName(d.FullName)) stack.Push(d.FullName);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // The folder went away or cannot be opened: nothing in it is counted or touched.
                    if (scan != null) scan.Complete = false;
                    if (dir == r.Path) r.Unavailable = true;
                }
            }
            if (since != null && (protection.Denies(r.Path) || r.Scope != protection.Scope(r.Path, attributes)))
            {
                r.Unavailable = true;
                continue;
            }
            if (sample != null && !r.Unavailable)
            {
                Phase = L.N("Kazanç tahmin ediliyor");
                ct.ThrowIfCancellationRequested();
                Measurement? entry = scan?.Finish(r, previous!.GetValueOrDefault(r.Path));
                if (!r.ReusedEstimate) r.EstimatedGain = sample.Estimate(ct);
                ct.ThrowIfCancellationRequested();
                if (entry != null && r.EstimatedGain is long gain && !protection.Denies(r.Path) && entry.SameRoot(r.Path))
                    r.Reading = entry with { Gain = gain };
            }
        }
        FinishedTargets = targets.Count;
        ReadingTime.Stop();
        foreach (TargetResult r in results) r.DiskAfter = r.DiskBefore;
        return (results, items);
    }

    void Add(FileInfo file, int target, TargetResult r, List<Item>? items, GainSample? sample, MeasurementScan? scan)
    {
        long length;
        try { length = file.Length; }
        catch (IOException)
        {
            if (scan != null) scan.Complete = false;
            return;
        }
        var (onDisk, compressed, blocked) = Native.Inspect(file.FullName, length, out var version);
        if (protection.ByFileId(version.Id)) return;
        bool eligible = !blocked && Worth(file.FullName, length, compressed);
        scan?.Include(file.FullName, version, onDisk, compressed, blocked, eligible);
        r.Activity?.Include(version, length, eligible);
        r.Files++;
        r.Logical += length;
        r.DiskBefore += onDisk;
        if (compressed) r.AlreadyCompressed++;
        else if (eligible)
        {
            r.LooseFiles++;
            r.Loose += length;
            sample?.Add(file.FullName, length);
        }
        items?.Add(new Item(file.FullName, length, onDisk, target, compressed, blocked, version));
        ScannedBytes += length;
        ScannedFiles++;
    }

    void Run(string phase, List<Item> work, List<TargetResult> results, CancellationToken ct,
        Func<Item, (Outcome, string?)> op, bool opening = false, int? workers = null)
    {
        DoneFiles = 0;
        DoneBytes = 0;
        TotalBytes = work.Sum(i => i.Length);
        TotalFiles = work.Count;
        Phase = phase;
        lock (pauseLock)
        {
            inRun = true;
            Work.Restart();
            Working = true;
        }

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
            Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = workers ?? threads, CancellationToken = ct }, item =>
            {
                go.Wait(ct);
                CurrentFile = item.Path;
                TargetResult r = results[item.Target];
                Outcome outcome;
                string? reason;
                try
                {
                    (outcome, reason) = !protection.Denies(item.Path)
                        ? op(item) : (Outcome.Failed, L.N("doğrulanamadı"));
                }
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
            foreach (TargetResult r in results)
            {
                // Btrfs reports encoded extents at their unpacked block size in statx. That is the
                // end of a restore. Infer the start from the volume delta instead of adding it twice.
                if (freeBefore != null && opening)
                    r.DiskBefore = Math.Max(0, r.DiskAfter - r.Delta);
                else
                    r.DiskAfter = Math.Max(0, r.DiskBefore + r.Delta);
            }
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
