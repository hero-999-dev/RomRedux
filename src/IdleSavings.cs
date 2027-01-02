using System.Security.Cryptography;
using System.Text;

namespace RomRedux;

// Old releases recorded no folder identity or packed count. Keep the first
// complete, protected observation separate from the historical run. Its key
// identifies that run without putting any target or child names in the cache.
internal sealed record IdleReference(string Key, DateTime MeasuredUtc, string? Scope,
    long Logical, long Disk, int Files, int PackedFiles)
{
    internal static string KeyOf(HistoryEntry entry) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(FormattableString.Invariant($"{entry.Path}\0{entry.When.Ticks}\0{entry.Run}"))));

    internal static bool Legacy(HistoryEntry h) => h.Action == "compress" && !h.Cancelled &&
        h.Scope == null && h.LogicalBytes == null && h.PackedFiles == null && h.Files > 0 &&
        h.After >= 0 && (h.Failed == 0 || h.Changed > 0);

    internal bool Valid(DateTime now) =>
        Key is { Length: 64 } && Key.All(char.IsAsciiHexDigit) &&
        Scope is { Length: 64 } && Scope.All(char.IsAsciiHexDigit) &&
        MeasuredUtc.Kind == DateTimeKind.Utc && MeasuredUtc.Year >= 2000 && MeasuredUtc <= now &&
        Files > 0 && Logical > 0 && Disk >= 0 && PackedFiles > 0 && PackedFiles <= Files;
}

// An offer is a short-lived explanation, not a remembered list of files or
// permission to write. Only the live target list can supply a work path.
internal sealed record IdleOffer(string Path, IdleReference Baseline, Measurement Stamp, int Candidates,
    int PackedNow, long? Loss, long? Gain = null)
{
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);
    internal static string Changed => L.T("Öneri artık geçerli değil. Dosyalar veya korumalar değişmiş olabilir. İşlem başlatılmadı.");
    internal string Reason => Fmt.When(Baseline.MeasuredUtc.ToLocalTime()) + "  ·  " + (Loss is long bytes
        ? L.F("Sıkıştırma kazancı {0} → {1} ({2} azaldı) · {3:N0} dosya yeniden sıkıştırılabilir",
            Fmt.Bytes(Baseline.Logical - Baseline.Disk), Fmt.Bytes(Baseline.Logical - Baseline.Disk - bytes), Fmt.Bytes(bytes), Candidates)
        : L.F("Sıkıştırılmış görünen dosyalar {0:N0} → {1:N0} · {2:N0} uygun dosya", Baseline.PackedFiles, PackedNow, Candidates))
        + (Gain is long back ? "  ·  " + L.F("yeniden sıkıştırınca ≈ {0} kazanılır", Fmt.Bytes(back)) : "");
    internal string DisplayPath => new(Path.Select(c => char.IsControl(c) ? ' ' : c).ToArray());

    // A later restore of a child must not be undone by offering its parent.
    // Only compare names from history. Do not stat them, including removed targets.
    internal static Dictionary<string, IdleReference> Baselines(Memory memory, bool includeUnmeasured = false)
    {
        var result = new Dictionary<string, IdleReference>(Paths);
        if (!memory.CanProcess || !memory.Suggests || memory.Targets.Count == 0) return result;
        var last = new Dictionary<string, int>(Paths);
        var history = memory.History;
        for (int i = 0; i < history.Count; i++)
            if (!history[i].UnfinishedRepeat) last[history[i].Path] = i;
        var now = DateTime.UtcNow;
        foreach (var path in memory.Targets)
        {
            if (!last.TryGetValue(path, out int index) ||
                !System.IO.Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
                path != Engine.Normalize(path) || System.IO.Path.GetPathRoot(path) == path) continue;
            var h = history[index];
            if (h.Action != "compress" || h.Cancelled || h.When.Year < 2000 || h.When.ToUniversalTime() > now) continue;
            if (RepeatTarget.LaterRestore(history, index, path) ||
                last.Any(p => p.Value > index && SelectionPreview.Overlap(path, p.Key))) continue;
            string key = IdleReference.KeyOf(h);
            if (IdleReference.Legacy(h))
            {
                if (memory.IdleReading(key) is { } saved && saved.Valid(now) && saved.MeasuredUtc >= h.When.ToUniversalTime())
                    result[path] = saved;
                else if (includeUnmeasured)
                    result[path] = new(key, h.When.ToUniversalTime(), null, 0, 0, 0, 0);
                continue;
            }
            if (h.Failed != 0 || h.LogicalBytes == null || h.PackedFiles == null) continue;
            var baseline = new IdleReference(key, h.When.ToUniversalTime(), h.Scope,
                h.LogicalBytes.Value, h.After, h.Files, h.PackedFiles.Value);
            if (baseline.Valid(now)) result[path] = baseline;
        }
        return result;
    }

    static bool Local(string path)
    {
        try
        {
            var drive = new DriveInfo(Native.VolumeOf(path));
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) return false;
#if LINUX
            return drive.DriveFormat == "btrfs";
#elif MAC
            return drive.DriveFormat.Equals("apfs", StringComparison.OrdinalIgnoreCase);
#else
            return drive.DriveFormat == "NTFS";
#endif
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    internal static List<IdleOffer> Find(Engine engine, IReadOnlyDictionary<string, IdleReference> baselines,
        CancellationToken token, Algorithm? method = null,
        List<IdleReference>? firstReadings = null, RestoreFilter? restores = null, List<TargetResult>? measured = null,
        List<string>? unknown = null)
    {
        token.ThrowIfCancellationRequested();
        var local = new Dictionary<string, IdleReference>(Paths);
        foreach (var (path, old) in baselines)
        {
            token.ThrowIfCancellationRequested();
            if (Local(path) && !engine.IsProtected(path)) local[path] = old;
        }
        var offers = new List<IdleOffer>();
        foreach (var current in engine.ReviewIdle(local, token, restores))
        {
            token.ThrowIfCancellationRequested();
            var reference = local[current.Path];
            // The same count the review makes: nothing left out for a restored part, and the date of the run to compare with.
            if (reference.Scope != null && !current.Unavailable && current.ReviewStamp != null && restores?.Filter(current.Path) == null)
                measured?.Add(current);
            if (reference.Scope == null)
            {
                if (firstReadings == null || current.Unavailable || current.ReviewStamp is not { } stamp) continue;
                var first = new IdleReference(reference.Key, stamp.MeasuredUtc, current.Scope,
                    current.Logical, current.DiskBefore, current.Files, current.AlreadyCompressed);
                if (first.Valid(DateTime.UtcNow)) firstReadings.Add(first);
            }
            else if (From(current, reference) is { } offer)
            {
                // The files there now may be others that no method makes smaller. While they are in use nobody can tell.
                long? gain = current.Gains?.For(method ?? GainEstimates.Methods[0]) ?? current.EstimatedGain;
                if (gain is null) unknown?.Add(current.Path);
                else if (gain > current.LittleGain) offers.Add(offer with { Gain = gain });
            }
        }
        return offers.OrderByDescending(a => a.Loss).ThenByDescending(a => a.Candidates).ToList();
    }

    /// <param name="r">What the folder holds now.</param>
    /// <param name="h">The reading it is compared with.</param>
    /// <param name="approved">The offer was made and accepted. The scan before compressing reads no file dates, so the
    /// signs of a rewrite are not asked for again; the folder itself still has to be the same.</param>
    internal static IdleOffer? From(TargetResult r, IdleReference h, bool approved = false)
    {
        if (r.Unavailable || r.ReviewStamp is not { } stamp || !h.Valid(DateTime.UtcNow) ||
            !Paths.Equals(r.Path, stamp.Path) || r.Scope != h.Scope || r.LooseFiles <= 0 || r.Loose <= 0 ||
            r.Files < r.AlreadyCompressed || r.AlreadyCompressed < 0 || r.DiskBefore < 0 || r.Logical < 0) return null;
        // New data alone, a deleted compressed file or a change to another folder on the volume is insufficient.
        // Files must have become plain: there are more of them, or one was written anew while another left.
        bool rewritten = r.Files - r.AlreadyCompressed > h.Files - h.PackedFiles || r.Activity is { RecentCandidates: > 0 };
        if (!approved && !rewritten) return null;
        if (!Native.PerFileSizes && r.AlreadyCompressed >= h.PackedFiles) return null;
        long? loss = null;
        if (Native.PerFileSizes)
        {
            long before = h.Logical - h.Disk;
            long now = Math.Max(0, r.Logical - r.DiskBefore);
            if (before <= now) return null;
            loss = before - now;
        }
        return new(r.Path, h, stamp, r.LooseFiles, r.AlreadyCompressed, loss);
    }

    internal bool Matches(TargetResult current) => From(current, Baseline, approved: true) is { } fresh &&
        fresh.Stamp.Root == Stamp.Root && fresh.Stamp.RootWrite == Stamp.RootWrite &&
        fresh.Stamp.Fingerprint == Stamp.Fingerprint && fresh.Loss == Loss && fresh.Candidates == Candidates;

    internal static bool StillListed(Memory memory, IReadOnlyList<IdleOffer> approved)
    {
        var listed = Baselines(memory);
        return approved.Count > 0 && SelectionPreview.Roots(approved.Select(a => a.Path)).Count == approved.Count &&
            approved.All(a => listed.TryGetValue(a.Path, out var h) && h == a.Baseline);
    }
}

// Called from the existing window timer. All state changes run on the UI
// thread. The desktop probe and the protected inventory run off that thread.
internal sealed class IdleSavings
{
    internal static readonly TimeSpan Quiet = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    /// <summary>Enough for a look at the few folders that are known to have changed.</summary>
    internal static readonly TimeSpan ShortQuiet = TimeSpan.FromMinutes(5);
    static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(30);
    readonly TimeProvider clock;
    readonly Func<Task<TimeSpan?>> input;
    DateTimeOffset next;
    DateTimeOffset nextChanged;
    DateTimeOffset postponed;
    bool probing;
    int generation;
    CancellationTokenSource? active;
    internal IReadOnlyList<IdleOffer> Offers { get; private set; } = [];
    internal bool Checking => active != null;
    internal bool SignalMissing { get; private set; }
    /// <summary>What the last finished check counted, and when it began.</summary>
    internal (DateTime StartedUtc, IReadOnlyList<TargetResult> Folders) Measured { get; private set; } = (default, []);
    /// <summary>Folders of the last finished check whose files could not be read, for example because a game is running.</summary>
    internal IReadOnlyList<string> Unknown { get; private set; } = [];
    internal static string Option => L.T("Boştayken öner");
    internal static string Hint => L.T("RomRedux açıkken bilgisayar 30 dakika boş kalırsa listedeki klasörleri kontrol eder. Yeniden sıkıştırmadan önce sorar.");
    internal static string NoSignal => L.T("Oturumun boşta kalma süresi okunamadı. Otomatik kontrol bekliyor.");
    internal static string Scanning => L.T("Sıkıştırma durumu kontrol ediliyor…");
    internal static string Title => L.T("Yeniden sıkıştırma önerisi");
    internal static string Explanation => L.T("Yalnızca seçtiğin klasörlerdeki uygun dosyalar yeniden sıkıştırılır. Geri kazanılacak alan değişebilir.");
    internal string Notice => NoticeOf(Offers);
    /// <summary>How much went, when every folder's own figure is known. No folder is named: a notification may be seen by others.</summary>
    internal static string NoticeOf(IReadOnlyList<IdleOffer> offers) => offers.Count > 0 && offers.All(o => o.Gain is > 0)
        ? L.F("{0:N0} klasörde sıkıştırma kazancı azaldı. Yeniden sıkıştırınca yaklaşık {1} kazanabilirsin.", offers.Count, Fmt.Bytes(Savings.Clamp(offers.Sum(o => (decimal)o.Gain!.Value))))
        : offers.Count > 0 && offers.All(o => o.Loss is > 0)
        ? L.F("{0:N0} klasörde sıkıştırma kazancı toplam {1} azaldı.", offers.Count, Fmt.Bytes(Savings.Clamp(offers.Sum(o => (decimal)o.Loss!.Value))))
        : L.F("{0:N0} klasörde sıkıştırma azalmış olabilir.", offers.Count);

    internal IdleSavings(TimeProvider? clock = null, Func<Task<TimeSpan?>>? input = null)
    {
        this.clock = clock ?? TimeProvider.System;
        this.input = input ?? SessionIdle.ReadAsync;
    }

    internal void Reset(bool postpone = false)
    {
        generation++;
        active?.Cancel();
        Offers = [];
        SignalMissing = false;
        if (postpone) postponed = clock.GetUtcNow() + Interval;
        next = nextChanged = postponed;
    }

    internal void Cancel() => active?.Cancel();

    /// <summary>Takes up offers another copy has found, so that a review can look at those folders again.</summary>
    internal void Take(IReadOnlyList<IdleOffer> offers)
    {
        if (!Checking && Offers.Count == 0) Offers = offers;
    }

    async Task<bool> IsIdle(TimeSpan quiet)
    {
        TimeSpan? idle = await Task.Run(input);
        SignalMissing = !idle.HasValue;
        return idle >= quiet;
    }

    // A review is an explicit click, so it can refresh an existing offer
    // while the user is active. Neither path invokes the compression engine.
    // With changed folders only those are looked at, and the offers for the others stay.
    internal async Task<bool> CheckAsync(Memory memory, Func<bool> free, Action<bool> setChecking, bool review = false,
        IReadOnlyCollection<string>? changed = null)
    {
        bool Wanted() => review ? memory.Suggests : changed != null ? memory.WatchFolders : memory.SuggestWhenIdle;
        if (probing || Checking || !free() || !Wanted() || !memory.CanProcess ||
            memory.Targets.Count == 0 || memory.History.Count == 0 ||
            (review ? Offers.Count == 0 : clock.GetUtcNow() < (changed != null ? nextChanged : next))) return false;
        probing = true;
        int version = generation;
        TimeSpan quiet = changed != null ? ShortQuiet : Quiet;
        if (changed != null) nextChanged = clock.GetUtcNow() + ProbeInterval; else next = clock.GetUtcNow() + ProbeInterval;
        try
        {
            if (!review && !await IsIdle(quiet)) return false;
            if (version != generation || !free() || !memory.CanProcess || !Wanted()) return false;
            var baselines = IdleOffer.Baselines(memory, includeUnmeasured: !review);
            if (review)
            {
                var existing = Offers.ToDictionary(a => a.Path, StringComparer.FromComparison(Native.PathComparison));
                foreach (string path in baselines.Keys.ToArray())
                    if (!existing.TryGetValue(path, out var offer) || offer.Baseline != baselines[path])
                        baselines.Remove(path);
            }
            if (changed != null)
                foreach (string path in baselines.Keys.Except(changed, StringComparer.FromComparison(Native.PathComparison)).ToArray())
                    baselines.Remove(path);
            if (baselines.Count == 0)
            {
                Unknown = [];
                if (changed != null) return true;
                Offers = [];
                next = clock.GetUtcNow() + Interval;
                return true;
            }
            using var lease = memory.BeginIdleCheck();
            if (lease == null) return false;
            var engine = memory.CreateEngine();
            if (!memory.CanProcess) return false;
            using var source = active = new CancellationTokenSource();
            setChecking(true);
            var firstReadings = new List<IdleReference>();
            var measured = new List<TargetResult>();
            var unknown = new List<string>();
            DateTime started = DateTime.UtcNow;
            var restores = new RestoreFilter(memory);
            var scan = Task.Run(() => IdleOffer.Find(engine, baselines, source.Token,
                Enum.TryParse(memory.Algorithm, true, out Algorithm method) ? method : null, firstReadings, restores, measured, unknown));
            if (!review)
            {
                while (!scan.IsCompleted && !source.IsCancellationRequested)
                {
                    if (await Task.WhenAny(scan, Task.Delay(1500, source.Token)) == scan) break;
                    if (!source.IsCancellationRequested && !await IsIdle(quiet)) source.Cancel();
                }
            }
            var found = await scan;
            source.Token.ThrowIfCancellationRequested();
            if (!review && !await IsIdle(quiet)) return false;
            if (source.IsCancellationRequested || version != generation ||
                !memory.CheckCurrentProfile() || !Wanted()) return false;
            if (firstReadings.Count != 0 && !memory.RememberIdleReadings(firstReadings)) return false;
            Measured = (started, measured);
            Unknown = unknown;
            if (changed != null)
            {
                Offers = [.. found, .. Offers.Where(a => !changed.Contains(a.Path, StringComparer.FromComparison(Native.PathComparison)))];
                return true;
            }
            Offers = found;
            next = clock.GetUtcNow() + Interval;
            return true;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or
            ArgumentException or InvalidOperationException or NotSupportedException or System.Security.SecurityException)
        {
            // No partial result, no fallback to older or unprotected targets.
            return false;
        }
        finally
        {
            probing = false;
            if (active != null)
            {
                active = null;
                setChecking(false);
            }
        }
    }
}
