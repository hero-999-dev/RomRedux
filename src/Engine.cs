using System.Collections.Concurrent;
using System.Diagnostics;

namespace RomRedux;

// Windows' WOF methods keep the numbers WOF takes; the others name the method of macOS (APFS) and Linux (Btrfs).
public enum Algorithm { Xpress4K = 0, Lzx = 1, Xpress8K = 2, Xpress16K = 3, Lzfse = 100, Lzvn = 101, Zstd = 200, Lzo = 201, Zlib = 202 }

/// <summary>What became of one file in a run.</summary>
// NoGain is a skip the system itself decided on: the file would not get smaller.
enum Outcome { Changed, Skipped, Denied, Failed, NoGain }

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
    public GainEstimates? Gains { get; set; }
    internal bool NeedsEstimate { get; private set; }
    internal void SelectMethod(Algorithm method)
    {
        NeedsEstimate = Gains == null || !Gains.Valid(Compressible) || Gains.For(method) == null;
        EstimatedGain = NeedsEstimate ? 0 : Gains!.For(method)!.Value;
    }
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
    public GainEstimates? Gains { get; internal set; }
    internal void Estimate(GainEstimates? gains)
    {
        Gains = gains;
        EstimatedGain = gains?.Default;
    }
    public bool Unavailable;

    /// <summary>
    /// A gain up to this is next to nothing: a few files never get smaller and stay as they are in every compressed folder.
    /// The right-click menu and the offers use the same measure.
    /// </summary>
    internal long LittleGain => Math.Clamp(DiskBefore / 100, 1L << 20, 100L << 20);

    /// <summary>
    /// A compression that found nothing there, as on a drive that is not plugged in. It gets no history line:
    /// that would pass for the latest compression, and the folder's return would look like lost savings.
    /// </summary>
    public bool Missed(bool compress) => compress && Unavailable && Files == 0 && Changed == 0 && Failed == 0;
    public bool ReusedEstimate { get; internal set; }
    public string? TargetKey { get; internal set; }
    internal NodeId? RestoredObject;
    internal Measurement? Reading;
    // Kept only in memory until the user reviews a suggestion. Never reused as a preview.
    internal Measurement? ReviewStamp;
    internal FileActivity? Activity;
    internal string? Scope;
    internal int? PackedAfter(bool compress) =>
        Unavailable ? null : Math.Clamp(AlreadyCompressed + (compress ? Changed : -Changed), 0, Files);
    internal int Busy => Failures.Count(f => Engine.Transient(f.Reason));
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
    /// <summary>Windows only: the drive has no compression filter yet and attaching it takes an administrator.</summary>
    public static readonly string DriveReason = L.N("bu diskte sıkıştırma için yönetici izni gerekiyor");

    // Reasons that pass by themselves: the file was open, had just been written or is gone.
    // Everything else (identity, access, disk, an unknown error) is a refusal.
    internal static bool Transient(string reason) =>
        reason is "kullanımda" or "yeni değişti, sonra yeniden dene" or "artık yok" or "dosya artık yok";

    const int ClusterSize = Native.ClusterSize;
    internal const long DecompressReserve = 512L << 20;
    const int MaxErrors = 20;
    const int SampleCount = 40;
    const int SampleBytes = 256 * 1024;
    const int MaxPieces = 16;
    const int SampleBlock = Native.ChunkSize;
    const int RecentDays = 14;

    // Links are not followed, and files that live in the cloud are left there: reading one would download it.
    static readonly EnumerationOptions Flat = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x400000,
    };
    // An inaccessible subtree must not look like a drop in the compressed count.
    static readonly EnumerationOptions CheckedFlat = new()
    {
        IgnoreInaccessible = false, AttributesToSkip = Flat.AttributesToSkip,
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

    /// <summary>For a look that nobody waits for: one thread only.</summary>
    internal bool Quiet { get; set; }

    // Pause: the threads finish the file in hand and wait before the next one; Stop still works while paused.
    readonly ManualResetEventSlim go = new(true);
    readonly Stopwatch pausedFor = new();
    readonly object pauseLock = new();
    volatile bool inRun;
    Stopwatch? running;

    public bool Paused => !go.IsSet;

    /// <summary>Whether Pause would do something now: files are being changed, or a measurement is reading.</summary>
    public bool CanPause => inRun;

    void BeginPausable(Stopwatch clock)
    {
        lock (pauseLock)
        {
            inRun = true;
            running = clock;
            clock.Restart();
        }
    }

    void EndPausable()
    {
        lock (pauseLock)
        {
            inRun = false;
            pausedFor.Stop();
            go.Set();
        }
    }

    /// <summary>How long the run stood paused, to leave out of its duration.</summary>
    public TimeSpan PausedTime => pausedFor.Elapsed;

    public void Pause()
    {
        lock (pauseLock)
        {
            if (!go.IsSet || !inRun) return;
            go.Reset();
            running!.Stop();
            pausedFor.Start();
        }
    }

    public void Resume()
    {
        lock (pauseLock)
        {
            if (go.IsSet) return;
            pausedFor.Stop();
            if (inRun) running!.Start();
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
        ReadForPreview(targets, ct, null);

    // Only the selection preview may reuse a gain estimate. Measure (including
    // the weekly worker), Compress and Decompress always use a fresh inventory.
    internal List<TargetResult> PreviewSelection(IReadOnlyList<string> targets, CancellationToken ct,
        IReadOnlyDictionary<string, Measurement> previous) =>
        ReadForPreview(targets, ct, previous);

    // The one reading that can be paused: the user started it and is watching it.
    List<TargetResult> ReadForPreview(IReadOnlyList<string> targets, CancellationToken ct, IReadOnlyDictionary<string, Measurement>? previous)
    {
        try { return Scan(targets, ct, collect: false, preview: true, previous: previous).Results; }
        finally { EndPausable(); }
    }

    public List<TargetResult> Compress(IReadOnlyList<string> targets, Algorithm algorithm, CancellationToken ct) =>
        CompressCore(targets, algorithm, ct, null, null);

    // Guard a user-approved suggestion with the same inventory that is about to
    // supply the work queue. Reject the entire selection before the first write.
    internal List<TargetResult> CompressReviewed(Memory owner, IReadOnlyList<IdleOffer> approved, Algorithm algorithm, CancellationToken ct)
    {
        if (!owner.CheckCurrentProfile() || !IdleOffer.StillListed(owner, approved))
            throw new InvalidOperationException(IdleOffer.Changed);
        return CompressCore(approved.Select(a => a.Path).ToArray(), algorithm, ct, approved, owner);
    }

    internal List<TargetResult> ReviewRepeat(Memory owner, IReadOnlyDictionary<string, RepeatTarget> targets, CancellationToken ct,
        Algorithm? method = null) =>
        Scan(targets.Keys.ToArray(), ct, collect: false, repeating: targets, restores: new(owner),
            settled: Settled(owner, method)).Results;

    // A repeat leaves out unchanged files that an earlier repeat already found no smaller with this method.
    static Func<FileVersion, bool>? Settled(Memory? owner, Algorithm? method) =>
        owner != null && method is { } m ? version => owner.KnownNoGain(version, m) : null;

    internal List<TargetResult> CompressRepeated(Memory owner, IReadOnlyList<RepeatApproval> batch, Algorithm algorithm, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!RepeatTarget.CurrentBatch(owner, this, batch)) throw new InvalidOperationException(IdleOffer.Changed);
        return CompressCore(batch.Select(a => a.Path).ToArray(), algorithm, ct, null, owner, batch);
    }

    List<TargetResult> CompressCore(IReadOnlyList<string> targets, Algorithm algorithm, CancellationToken ct,
        IReadOnlyList<IdleOffer>? approved, Memory? owner, IReadOnlyList<RepeatApproval>? repeated = null)
    {
        var comparer = StringComparer.FromComparison(Native.PathComparison);
        var restores = owner == null ? null : new RestoreFilter(owner);
        // The second scan has to count the same files as the review that was confirmed.
        var settled = Settled(owner, repeated is { Count: > 0 } ? repeated[0].Method : null);
        var (results, items) = Scan(targets, ct, watching: approved?.ToDictionary(a => a.Path, a => a.Baseline, comparer),
            repeating: repeated?.ToDictionary(a => a.Path, a => a.Target, comparer), restores: restores, settled: settled);
        if (approved != null || repeated != null)
        {
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < results.Count; i++)
                if (!(approved?[i].Matches(results[i]) ?? repeated![i].Matches(results[i])) || protection.Denies(results[i].Path))
                    throw new InvalidOperationException(IdleOffer.Changed);
        }
        var work = new List<Item>();
        foreach (Item i in items)
        {
            if (!i.Blocked && Worth(i.Path, i.Length, i.Compressed) && settled?.Invoke(i.Version) != true) work.Add(i);
            else results[i.Target].Skipped++;
        }
        // The confirmation may have been open a while. A changed protection
        // copy or an externally replaced profile also invalidates the batch.
        if (approved != null && (owner == null || !owner.CheckCurrentProfile() || !IdleOffer.StillListed(owner, approved)))
            throw new InvalidOperationException(IdleOffer.Changed);
        if (repeated != null && (owner == null || !RepeatTarget.CurrentBatch(owner, this, repeated)))
            throw new InvalidOperationException(IdleOffer.Changed);
        var filters = restores == null ? null : targets.Select(restores.Filter).ToArray();
        Run(L.N("Sıkıştırılıyor"), work, results, ct, i =>
        {
            if ((repeated != null && !repeated[i.Target].Target.Current(this)) ||
                (filters?[i.Target] is { } veto && protection.Denies(i.Path, restored: veto)))
                return (Outcome.Failed, L.N("doğrulanamadı"));
#if MAC
            // APFS exchanges the verified copy. Only a directly selected file
            // changes its root identity. Never bind to a fresh path lookup.
            var root = results[i.Target];
            var done = Native.CompressFile(i.Path, algorithm, ct, i.Version, protection,
                i.Path == root.Path && root.TargetKey != null ? key => root.TargetKey = key : null);
#else
            var done = Native.CompressFile(i.Path, algorithm, ct, i.Version, protection);
#endif
            if (done.Item1 == Outcome.NoGain && owner != null) RememberNoGain(owner, i, algorithm);
            return done;
        });
        foreach (var r in results)
            if (r.TargetKey != null && (r.Unavailable || protection.Denies(r.Path) || Native.TargetKey(r.Path) != r.TargetKey))
                r.TargetKey = null;
        return results;
    }

    // Only a file that still is what the scan saw is remembered; anything else is tried again.
    // The attempt itself moves the change time on NTFS, so that one field is taken as it is now.
    static void RememberNoGain(Memory owner, Item item, Algorithm algorithm)
    {
        try
        {
            var (_, compressed, blocked) = Native.Inspect(item.Path, item.Length, out var now);
            if (!compressed && !blocked &&
                now with { Changed = item.Version.Changed, ChangeNsec = item.Version.ChangeNsec } == item.Version)
                owner.RememberNoGain(now, algorithm);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // Keep diagnostics on the same protected, metadata-only path as Measure. History never supplies a work list.
    internal List<TargetResult> Review(IReadOnlyList<string> targets, CancellationToken ct,
        IReadOnlyDictionary<string, DateTime> since) =>
        Scan(targets, ct, collect: false, since: since).Results;

    internal List<TargetResult> ReviewIdle(IReadOnlyDictionary<string, IdleReference> baselines, CancellationToken ct,
        RestoreFilter? restores = null) =>
        Scan(SelectionPreview.Roots(baselines.Keys), ct, collect: false, watching: baselines, restores: restores, regain: true,
            since: baselines.ToDictionary(b => b.Key, b => b.Value.MeasuredUtc.ToLocalTime(), StringComparer.FromComparison(Native.PathComparison))).Results;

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
        foreach (var r in results)
            if (!r.Unavailable && !protection.Denies(r.Path) && Native.Identity(r.Path, false, out var id, out _, out _))
                r.RestoredObject = id;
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
                var samples = results.Select(_ => new GainSample(protection, go)).ToArray();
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
                        r.Estimate(samples[i].Estimate(ct));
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
        // The threads share folders, not whole roots: one large root would otherwise keep a single thread busy
        // while the others wait. Last in, first out, so roots are finished one after another.
        using var work = new BlockingCollection<(Candidate Root, string Dir)>(new ConcurrentStack<(Candidate, string)>());
        int unfinished = roots.Count;
        foreach (string root in roots) work.Add((new Candidate(root, new(protection, go)), root), ct);
        if (unfinished == 0) work.CompleteAdding();
        DateTime recent = DateTime.UtcNow.AddDays(-RecentDays);
        Parallel.For(0, threads, options, _ =>
        {
            foreach (var (root, dir) in work.GetConsumingEnumerable(ct))
            {
                try
                {
                    foreach (string below in Look(root, dir, recent, ct))
                    {
                        Interlocked.Increment(ref root.Open);
                        work.Add((root, below), ct);
                    }
                }
                finally
                {
                    // Also after a failure, or the other threads would wait for this folder for ever.
                    if (Interlocked.Decrement(ref root.Open) == 0)
                    {
                        if (root.Folder.Compressible >= MinGain) scanned.Add((root.Folder, root.Sample));
                        Interlocked.Increment(ref FinishedTargets);
                        if (Interlocked.Decrement(ref unfinished) == 0) work.CompleteAdding();
                    }
                }
            }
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
            pair.Folder.Gains = pair.Sample.Estimate(ct);
            pair.Folder.SelectMethod(GainEstimates.Methods[0]);
            if (pair.Folder.Gains?.AnyAtLeast(MinGain) == true) worthIt.Add(pair.Folder);
            Interlocked.Increment(ref FinishedTargets);
        });
        ReadingTime.Stop();
        return worthIt.OrderByDescending(s => s.EstimatedGain).ToList();
    }

    sealed class Candidate(string path, GainSample sample)
    {
        public readonly Suggestion Folder = new() { Path = path };
        public readonly GainSample Sample = sample;
        public int Open = 1;
    }

    // Counts one folder's files into its root and returns the folders below it.
    List<string> Look(Candidate root, string dir, DateTime recent, CancellationToken ct)
    {
        var below = new List<string>();
        ct.ThrowIfCancellationRequested();
        if (dir == root.Folder.Path ? protection.Denies(dir) : protection.DeniesBelow(dir)) return below;
        CurrentFile = dir;
        int files = 0;
        long logical = 0, disk = 0, changed = 0;
        var worth = new List<(string Path, long Length)>();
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
                long onDisk = length;
                if (!ListingIsEnough(f, length))
                {
                    (onDisk, bool compressed, bool blocked) = Native.Inspect(f.FullName, length, out var version);
                    if (protection.ByFileId(version.Id)) continue;
                    // A blocked file is not even read: on a Mac it may live in iCloud and reading would download it.
                    if (!blocked && Worth(f.FullName, length, compressed)) worth.Add((f.FullName, length));
                }
                files++;
                logical += length;
                disk += onDisk;
                if (f.LastWriteTimeUtc > recent) changed += length;
                Interlocked.Increment(ref ScannedFiles);
                Interlocked.Add(ref ScannedBytes, length);
            }
            foreach (DirectoryInfo d in info.EnumerateDirectories("*", Flat))
            {
                if (!protection.ByName(d.FullName)) below.Add(d.FullName);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        lock (root)
        {
            root.Folder.Files += files;
            root.Folder.Logical += logical;
            root.Folder.OnDisk += disk;
            root.Folder.RecentBytes += changed;
            foreach (var (path, length) in worth)
            {
                root.Folder.Compressible += length;
                root.Sample.Add(path, length);
            }
        }
        return below;
    }

    // Opening a file is what costs time on Windows. One that is never compressed is counted from the folder
    // listing alone, unless the listing says that NTFS itself stores it smaller.
    static bool ListingIsEnough(FileInfo file, long length) => OperatingSystem.IsWindows() &&
        !Worth(file.FullName, length, compressed: false) &&
        (file.Attributes & (FileAttributes.Compressed | FileAttributes.SparseFile)) == 0;

    static bool Media(string path, long length)
    {
        string extension = Path.GetExtension(path);
        return MediaExtensions.Contains(extension) ||
            (length > VideoTsBytes && extension.Equals(".ts", StringComparison.OrdinalIgnoreCase));
    }

    static bool Worth(string path, long length, bool compressed) =>
        length > ClusterSize && !compressed && !Media(path, length) && !PoorExtensions.Contains(Path.GetExtension(path));

    // Both ways of adding a target use the same size-weighted sample, bounded independently of folder size.
    // One entry more than the sample is kept: its key is the threshold that tells how likely
    // each kept file was to be drawn, so a file that is always drawn is not counted like a rare one.
    sealed class GainSample(Protection protection, ManualResetEventSlim go)
    {
        readonly PriorityQueue<(string Path, long Length), double> files = new();
        long eligible;

        public void Add(string path, long length)
        {
            eligible += length;
            double key = Math.Log(1 - Random.Shared.NextDouble()) / length;
            if (files.Count <= SampleCount) files.Enqueue((path, length), key);
            else if (files.TryPeek(out _, out double lowest) && key > lowest) files.EnqueueDequeue((path, length), key);
        }

        public GainEstimates? Estimate(CancellationToken ct)
        {
            if (eligible == 0) return GainEstimates.From(new long[GainEstimates.Methods.Length]);
            return SampleGains(Weighted(files.UnorderedItems.Select(s => (s.Element.Path, s.Element.Length, s.Priority)).ToList()),
                eligible, ct, protection, go);
        }
    }

    // With every eligible file in hand each one stands for its own bytes. Otherwise the lowest
    // key is the threshold: a file of that length was kept with probability 1 - exp(length * key),
    // and stands for length / probability bytes (about the same for all small files, its own
    // length for a file too large to miss).
    internal static List<(string Path, long Length, double Weight)> Weighted(List<(string Path, long Length, double Key)> kept)
    {
        if (kept.Count <= SampleCount) return kept.Select(k => (k.Path, k.Length, (double)k.Length)).ToList();
        int drop = 0;
        for (int i = 1; i < kept.Count; i++)
            if (kept[i].Key < kept[drop].Key) drop = i;
        double threshold = kept[drop].Key;
        var result = new List<(string, long, double)>(kept.Count - 1);
        for (int i = 0; i < kept.Count; i++)
        {
            if (i == drop) continue;
            double exponent = -kept[i].Length * threshold;
            double chance = exponent < 1e-5 ? exponent - exponent * exponent / 2 : 1 - Math.Exp(-exponent);
            result.Add((kept[i].Path, kept[i].Length, chance > 0 ? kept[i].Length / chance : kept[i].Length));
        }
        return result;
    }

    // A file that stands for a large share of the target is read in several places,
    // one per equal stretch of the file, so one unusual region cannot decide the total.
    internal static int Pieces(double share, long length) =>
        (int)Math.Clamp(Math.Min(Math.Round(share * SampleCount), length / SampleBytes), 1, MaxPieces);

    static GainEstimates? SampleGains(List<(string Path, long Length, double Weight)> samples, long eligible,
        CancellationToken ct, Protection protection, ManualResetEventSlim go)
    {
        var buffer = new byte[SampleBytes];
        using var encoder = new GainEncoder();
        double all = samples.Sum(s => s.Weight);
        foreach (var (path, length, weight) in samples)
        {
            go.Wait(ct);
            try
            {
                if (protection.Denies(path) || Native.Probe(path, length).Blocked) continue;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
                if (file.Length != length) continue;
                int want = (int)Math.Min(SampleBytes, length);
                int pieces = Pieces(all > 0 ? weight / all : 0, length);
                long stretch = length / pieces;
                for (int p = 0; p < pieces; p++)
                {
                    ct.ThrowIfCancellationRequested();
                    long room = (pieces == 1 ? length : stretch) - want;
                    file.Position = p * stretch / SampleBlock * SampleBlock + (room > 0 ? Random.Shared.NextInt64(0, room / SampleBlock + 1) * SampleBlock : 0);
                    int read = file.ReadAtLeast(buffer.AsSpan(0, want), want, throwOnEndOfStream: false);
                    if (read != want || protection.Denies(path)) break;
                    encoder.Include(buffer, read, length, weight / pieces, ct);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return encoder.Finish(eligible);
    }

    void StartReading(int targets, bool pausable = false)
    {
        Working = EstimatingBatch = false;
        ScannedBytes = PriorFiles = 0;
        ScannedFiles = FinishedTargets = 0;
        TotalTargets = targets;
        CurrentFile = "";
        if (pausable) BeginPausable(ReadingTime); else ReadingTime.Restart();
    }

    (List<TargetResult> Results, List<Item> Items) Scan(IReadOnlyList<string> targets, CancellationToken ct,
        bool collect = true, bool preview = false, IReadOnlyDictionary<string, Measurement>? previous = null,
        IReadOnlyDictionary<string, DateTime>? since = null, IReadOnlyDictionary<string, IdleReference>? watching = null,
        IReadOnlyDictionary<string, RepeatTarget>? repeating = null, RestoreFilter? restores = null,
        Func<FileVersion, bool>? settled = null, bool regain = false)
    {
        bool strict = watching != null || repeating != null;
        var enumeration = strict ? CheckedFlat : Flat;
        // The checks nobody waits for stay on one thread.
        var side = new ParallelOptions { MaxDegreeOfParallelism = strict || Quiet ? 1 : threads, CancellationToken = ct };
        StartReading(targets.Count, preview);
        if (previous != null && targets.All(t => previous.TryGetValue(t, out var item) && item.Valid(DateTime.UtcNow)))
            PriorFiles = targets.Sum(t => (long)previous[t].Files);
        var results = new List<TargetResult>();
        var items = new List<Item>();
        for (int t = 0; t < targets.Count; t++)
        {
            go.Wait(ct);
            Phase = L.N("Taranıyor");
            FinishedTargets = t;
            CurrentFile = targets[t];
            var r = new TargetResult { Path = targets[t] };
            results.Add(r);
            var veto = restores?.Filter(r.Path);
            if (protection.Denies(r.Path, restored: veto)) { r.Unavailable = true; continue; }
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
            if (collect || repeating != null) r.TargetKey = Native.TargetKey(r.Path);
            if (collect || since != null || strict) r.Scope = protection.Scope(r.Path, attributes);
            if (repeating != null && (r.Scope == null || r.TargetKey != repeating[r.Path].Identity))
            {
                r.Unavailable = true;
                continue;
            }
            if (watching != null && ((attributes & FileAttributes.Directory) == 0 || r.Scope == null ||
                (watching[r.Path].Scope is { } expected && r.Scope != expected)))
            {
                r.Unavailable = true;
                continue;
            }
            GainSample? sample = preview || regain ? new(protection, go) : null;
            using var scan = previous != null || strict ? new MeasurementScan(r.Path) : null;
            void Include(FileInfo file, Reading? reading)
            {
                ct.ThrowIfCancellationRequested();
                Add(file, reading, t, r, collect ? items : null, sample, scan, veto, settled);
            }
            var stack = new Stack<string>();
            if ((attributes & FileAttributes.Directory) == 0)
            {
                var single = new FileInfo(r.Path);
                if (!protection.ByName(single.FullName)) Include(single, Read(single));
            }
            else stack.Push(r.Path);
            while (stack.Count > 0)
            {
                go.Wait(ct);
                string dir = stack.Pop();
                if (dir == r.Path ? protection.Denies(dir, restored: veto) : protection.DeniesBelow(dir, veto))
                {
                    if (dir == r.Path) r.Unavailable = true;
                    continue;
                }
                CurrentFile = dir;
                try
                {
                    var info = new DirectoryInfo(dir);
                    foreach (FileInfo[] part in info.EnumerateFiles("*", enumeration).Where(f => !protection.ByName(f.FullName)).Chunk(512))
                    {
                        // Asking Windows about a file is slow and may go side by side. Counting keeps the folder's
                        // own order: the fingerprint of a measurement depends on it.
                        var readings = new Reading?[part.Length];
                        void Ask(int i)
                        {
                            go.Wait(ct);
                            readings[i] = Read(part[i]);
                        }
                        if (part.Length < 8) for (int i = 0; i < part.Length; i++) Ask(i);
                        else Parallel.For(0, part.Length, side, Ask);
                        for (int i = 0; i < part.Length; i++) Include(part[i], readings[i]);
                    }
                    foreach (DirectoryInfo d in info.EnumerateDirectories("*", enumeration))
                    {
                        ct.ThrowIfCancellationRequested();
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
            if ((since != null || strict) && (protection.Denies(r.Path) || r.Scope != protection.Scope(r.Path, attributes) ||
                (repeating != null && Native.TargetKey(r.Path) != r.TargetKey)))
            {
                r.Unavailable = true;
                continue;
            }
            if (strict && !r.Unavailable) r.ReviewStamp = scan!.Finish(r, null);
            // Files are only read where compression went: what is there now may not get any smaller.
            if (regain && IdleOffer.From(r, watching![r.Path]) != null) r.Estimate(sample!.Estimate(ct));
            if (preview && sample != null && !r.Unavailable)
            {
                Phase = L.N("Kazanç tahmin ediliyor");
                ct.ThrowIfCancellationRequested();
                Measurement? entry = scan?.Finish(r, previous!.GetValueOrDefault(r.Path));
                if (!r.ReusedEstimate) r.Estimate(sample.Estimate(ct));
                ct.ThrowIfCancellationRequested();
                if (entry != null && r.EstimatedGain is long gain && !protection.Denies(r.Path) && entry.SameRoot(r.Path))
                    r.Reading = entry with { Gain = gain, Gains = r.Gains };
            }
        }
        FinishedTargets = targets.Count;
        ReadingTime.Stop();
        foreach (TargetResult r in results) r.DiskAfter = r.DiskBefore;
        return (results, items);
    }

    readonly record struct Reading(long Length, long OnDisk, bool Compressed, bool Blocked, FileVersion Version, bool Reliable);

    static Reading? Read(FileInfo file)
    {
        long length;
        try { length = file.Length; }
        catch (IOException) { return null; }
        var (onDisk, compressed, blocked) = Native.InspectMeasured(file.FullName, length, out var version, out bool reliable);
        return new(length, onDisk, compressed, blocked, version, reliable);
    }

    void Add(FileInfo file, Reading? reading, int target, TargetResult r, List<Item>? items, GainSample? sample, MeasurementScan? scan,
        Func<NodeId, bool>? restored, Func<FileVersion, bool>? settled = null)
    {
        if (reading == null)
        {
            if (scan != null) scan.Complete = false;
            return;
        }
        var (length, onDisk, compressed, blocked, version, reliable) = reading.Value;
        if (protection.ByFileId(version.Id) || restored?.Invoke(version.Id) == true) return;
        if (scan != null && !reliable) scan.Complete = false;
        bool eligible = !blocked && Worth(file.FullName, length, compressed) && settled?.Invoke(version) != true;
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
        BeginPausable(Work);
        Working = true;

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
                    case Outcome.Skipped or Outcome.NoGain: Interlocked.Increment(ref r.Skipped); break;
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
            EndPausable();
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
