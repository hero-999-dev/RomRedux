using System.Text.Json;
#if !MAC && !LINUX
using System.Diagnostics;
#endif

namespace RomRedux;

/// <summary>What one folder came to when it was last looked at. The key names the compression it is compared with.</summary>
internal sealed record ReviewEntry(string Path, string Key, DateTime WhenUtc, string? Scope, int Files, long Logical,
    long Disk, int Packed, int LooseFiles, long Loose, long NewBytes, long EditedBytes, long Recent, int Unknown)
{
    internal static ReviewEntry From(TargetResult r, string key, DateTime startedUtc) => new(r.Path, key, startedUtc, r.Scope,
        r.Files, r.Logical, r.DiskBefore, r.AlreadyCompressed, r.LooseFiles, r.Loose,
        r.Activity?.NewBytes ?? 0, r.Activity?.EditedBytes ?? 0, r.Activity?.RecentCandidates ?? 0, r.Activity?.Unknown ?? 0);

    internal bool Valid(DateTime now) => Path is { Length: > 0 } && Key is { Length: 64 } &&
        WhenUtc.Kind == DateTimeKind.Utc && WhenUtc <= now && Files >= 0 && Logical >= 0 && Disk >= 0 &&
        Packed >= 0 && Packed <= Files && LooseFiles >= 0 && LooseFiles <= Files && Loose >= 0 &&
        NewBytes >= 0 && EditedBytes >= 0 && Recent >= 0 && Unknown >= 0;

    internal TargetResult Result() => new()
    {
        Path = Path, Scope = Scope, Files = Files, Logical = Logical, DiskBefore = Disk, AlreadyCompressed = Packed,
        LooseFiles = LooseFiles, Loose = Loose, Activity = new FileActivity(NewBytes, EditedBytes, Recent, Unknown),
    };
}

/// <summary>The last answer to "what filled up again", kept beside the memory so that it can be opened again at once.
/// Without a full scan it holds the single folders that were looked at.</summary>
internal sealed record SavedReview(string Protection, DateTime? FullUtc, ReviewEntry[] Entries)
{
    const string FileName = "review.json";
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);

    /// <summary>Null when there is none, or when the protected folders are others than at the time.</summary>
    internal static SavedReview? Read(Memory memory)
    {
        DateTime now = DateTime.UtcNow;
        return ReviewFile.Read<SavedReview>(memory, FileName) is { Entries: not null } saved && memory.CanProcess &&
            saved.Protection != null && saved.Protection == memory.ProtectionStamp &&
            (saved.FullUtc is not { } full || full.Kind == DateTimeKind.Utc && full <= now)
            ? saved with { Entries = [.. saved.Entries.Where(e => e != null && e.Valid(now))] } : null;
    }

    /// <summary>Takes in what was just measured. Without <paramref name="only"/> the whole list was.</summary>
    internal static SavedReview? Keep(Memory memory, SpaceReview measured, DateTime startedUtc, IReadOnlyCollection<string>? only = null)
    {
        if (memory.ProtectionStamp is not { } protection) return null;
        var fresh = measured.Rows.Select(r => ReviewEntry.From(r.Current, IdleReference.KeyOf(r.Previous), startedUtc));
        SavedReview? old = only == null ? null : Read(memory);
        var saved = old == null ? new SavedReview(protection, only == null ? startedUtc : null, [.. fresh])
            : old with { Entries = [.. old.Entries.Where(e => !only!.Contains(e.Path, Paths)), .. fresh] };
        ReviewFile.Write(memory, FileName, saved);
        return saved;
    }

    /// <summary>After records were deleted nothing that was measured against them stays behind either.</summary>
    internal static void Prune(Memory memory)
    {
        var keys = memory.History.Select(IdleReference.KeyOf).ToHashSet(StringComparer.Ordinal);
        WaitingOffers.Prune(memory, keys);
        if (ReviewFile.Read<SavedReview>(memory, FileName) is { } saved)
            ReviewFile.Write(memory, FileName, saved with { Entries = [.. (saved.Entries ?? []).Where(e => e?.Key != null && keys.Contains(e.Key))] });
#if !MAC && !LINUX
        // A running background copy does this itself as soon as it sees the changed memory.
        if (WatchRecord.Read(memory) is { } watch && !watch.Alive(memory)) WatchRecord.Empty(memory);
#endif
    }
}

/// <summary>
/// The offers that wait for an answer. The copy beside the clock finds them while no window is open, so they are kept beside
/// the memory for the window to show. They are never a permission: before anything is written the folders are read again.
/// </summary>
internal sealed record WaitingOffers(string Protection, DateTime? LaterUtc, IdleOffer[] Offers)
{
    const string FileName = "offers.json";
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);

    static WaitingOffers? Load(Memory memory) =>
        ReviewFile.Read<WaitingOffers>(memory, FileName) is { Offers: not null } kept &&
        kept.Protection != null && kept.Protection == memory.ProtectionStamp
            ? kept with { Offers = [.. kept.Offers.Where(o => o is { Path.Length: > 0, Baseline: not null, Stamp: not null })] } : null;

    /// <summary>What still stands: the folder is listed, its last compression is the same one and nobody put the offer off.</summary>
    internal static IReadOnlyList<IdleOffer> Read(Memory memory)
    {
        if (!memory.CanProcess || Load(memory) is not { Offers.Length: > 0 } kept) return [];
        DateTime now = DateTime.UtcNow;
        if (kept.LaterUtc is { } later && now < later && later - now <= IdleSavings.Interval) return [];
        var listed = IdleOffer.Baselines(memory);
        return [.. kept.Offers.Where(o => listed.TryGetValue(o.Path, out var h) && h == o.Baseline &&
            o.Stamp.MeasuredUtc <= now && now - o.Stamp.MeasuredUtc <= TimeSpan.FromDays(7))];
    }

    /// <summary>Takes in the result of a check.</summary>
    /// <param name="looked">The folders that were looked at; null when it was the whole list.</param>
    /// <param name="unknown">Those among them that could not be read: what was known about them stays.</param>
    internal static void Keep(Memory memory, IReadOnlyList<IdleOffer> offers, IReadOnlyCollection<string>? looked, IReadOnlyCollection<string> unknown)
    {
        if (memory.ProtectionStamp is not { } protection) return;
        var old = Load(memory);
        if (old == null && offers.Count == 0) return;
        var before = old?.Offers ?? [];
        var stay = before.Where(o => !offers.Any(n => Paths.Equals(n.Path, o.Path)) &&
            (unknown.Contains(o.Path, Paths) || looked != null && !looked.Contains(o.Path, Paths)));
        // Put off were the folders known at the time, not one that came after.
        bool added = offers.Any(n => !before.Any(o => Paths.Equals(n.Path, o.Path)));
        ReviewFile.Write(memory, FileName, new WaitingOffers(protection, added ? null : old?.LaterUtc, [.. offers, .. stay]));
    }

    internal static void Postpone(Memory memory)
    {
        if (Load(memory) is { } kept) ReviewFile.Write(memory, FileName, kept with { LaterUtc = DateTime.UtcNow + IdleSavings.Interval });
    }

    internal static void Prune(Memory memory, HashSet<string> keys)
    {
        if (ReviewFile.Read<WaitingOffers>(memory, FileName) is { } kept)
            ReviewFile.Write(memory, FileName, kept with { Offers = [.. (kept.Offers ?? []).Where(o => o?.Baseline?.Key != null && keys.Contains(o.Baseline.Key))] });
    }
}

static class ReviewFile
{
    internal static T? Read<T>(Memory memory, string name) where T : class
    {
        try { return memory.ReadBeside(name) is { } bytes ? JsonSerializer.Deserialize<T>(bytes) : null; }
        catch (JsonException) { return null; }
    }

    internal static void Write<T>(Memory memory, string name, T value) =>
        memory.WriteBeside(name, JsonSerializer.SerializeToUtf8Bytes(value));
}

#if !MAC && !LINUX
internal sealed record WatchedFolder(string Path, DateTime SinceUtc, DateTime? NoticedUtc, bool Unreadable = false);

/// <summary>What the copy beside the clock has seen. Only that copy writes it; a window reads it.</summary>
internal sealed record WatchRecord(string? Protection, int Process, WatchedFolder[] Folders, ReviewEntry[] Readings)
{
    const string FileName = "watching.json";

    internal static WatchRecord? Read(Memory memory) =>
        ReviewFile.Read<WatchRecord>(memory, FileName) is { Folders: not null, Readings: not null } record ? record : null;
    internal static void Empty(Memory memory) => new WatchRecord(null, 0, [], []).Write(memory);
    internal void Write(Memory memory) => ReviewFile.Write(memory, FileName, this);

    internal IEnumerable<ReviewEntry> Measured(Memory memory)
    {
        DateTime now = DateTime.UtcNow;
        return Protection != null && Protection == memory.ProtectionStamp ? Readings.Where(e => e != null && e.Valid(now)) : [];
    }

    internal bool Alive(Memory memory)
    {
        if (Process <= 0) return false;
        try
        {
            using var copy = System.Diagnostics.Process.GetProcessById(Process);
            return Background.Running(memory.ProfileFile);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }
}
#endif

internal enum Watching { Unsupported, Off, Stopped, Starting, On }

/// <summary>
/// The kept answer together with what was seen since. Reads two small files and no folder; the full comparison is only
/// put together when it is asked for.
/// </summary>
internal sealed class LastReview
{
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);
    // RomRedux's own last writes are noticed a few seconds after the run has been written down.
    static readonly TimeSpan OwnWrites = TimeSpan.FromSeconds(30);

    readonly Memory memory;
    readonly List<SpaceReview.Row> rows = [];
    readonly int listed, missing;
    internal DateTime? FullUtc { get; }
    /// <summary>When single folders were looked at after the full scan, or without one.</summary>
    internal DateTime? LaterUtc { get; }
    /// <summary>Folders that changed after they were looked at, or that have no figures yet.</summary>
    internal IReadOnlyList<string> Changed { get; } = [];
    /// <summary>Folders that nobody watches, for example on an external drive.</summary>
    internal int Gaps { get; }
    /// <summary>Folders nobody has looked at yet.</summary>
    internal int Never { get; }
    /// <summary>Folders the copy beside the clock still has to look at: these and the ones it did not watch for a while.</summary>
    internal int Waiting { get; }
    /// <summary>Whether there is anything to show without a scan.</summary>
    internal bool Ready => FullUtc != null || rows.Count > 0;
    internal int Watched { get; }
    internal Watching State { get; }

    internal SpaceReview Review() => new(memory, rows, listed - rows.Count - missing);

    internal LastReview(Memory memory, IReadOnlyCollection<string> paths, SavedReview? kept = null)
    {
        this.memory = memory;
        var seen = new Dictionary<string, (DateTime Since, DateTime? Noticed, bool Unreadable)>(Paths);
        IEnumerable<ReviewEntry> measured = [];
#if MAC || LINUX
        State = Watching.Unsupported;
#else
        State = !memory.WatchFolders ? Watching.Off : Watching.Stopped;
        if (WatchRecord.Read(memory) is { } record)
        {
            measured = record.Measured(memory);
            if (State != Watching.Off && record.Alive(memory))
            {
                State = Watching.On;
                foreach (var f in record.Folders)
                    if (f?.Path != null) seen[f.Path] = (f.SinceUtc, f.NoticedUtc, f.Unreadable);
                Watched = seen.Count;
            }
        }
        if (State == Watching.Stopped && Background.Running(memory.ProfileFile)) State = Watching.Starting;
#endif
        var (last, compressed) = SpaceReview.Listed(memory);
        listed = compressed.Count;
        var saved = kept ?? SavedReview.Read(memory);
        FullUtc = saved?.FullUtc;
        var newest = new Dictionary<string, ReviewEntry>(Paths);
        foreach (var e in (saved?.Entries ?? []).Concat(measured))
            if (!newest.TryGetValue(e.Path, out var other) || e.WhenUtc > other.WhenUtc) newest[e.Path] = e;
        var changed = new List<string>();
        foreach (string path in SelectionPreview.Roots(paths.Where(compressed.Contains).Distinct(Paths)))
        {
            var h = last[path];
            DateTime ended = h.When.ToUniversalTime();
            TargetResult current;
            DateTime looked;
            bool covered = seen.TryGetValue(path, out var watch);
            if (newest.TryGetValue(path, out var entry) && entry.Key == IdleReference.KeyOf(h))
            {
                current = entry.Result();
                looked = entry.WhenUtc;
                if (!(looked <= FullUtc) && !(LaterUtc > looked)) LaterUtc = looked;
            }
            else if (FullUtc is not { } full || ended <= full)
            {
                // Nobody has looked, or the full scan could not read it.
                if (FullUtc == null && !watch.Unreadable) missing++;
                if (covered ? !watch.Unreadable : FullUtc == null && State != Watching.On) { Never++; Waiting++; }
                else if (!covered && FullUtc == null) Gaps++;
                continue;
            }
            else if (h is { Failed: 0, LogicalBytes: >= 0 and long logical, PackedFiles: >= 0 and int packed, Scope: not null, After: >= 0 } && packed <= h.Files)
            {
                // Compressed after the scan: nothing has filled up again when the run ended.
                current = new TargetResult { Path = path, Scope = h.Scope, Files = h.Files, Logical = logical, DiskBefore = h.After, AlreadyCompressed = packed };
                looked = ended + OwnWrites;
            }
            else { changed.Add(path); continue; }
            rows.Add(new(current, h, SpaceReview.Same(current, h)));
            if (!covered) Gaps++;
            else if (watch.Noticed > looked) changed.Add(path);
            else if (watch.Since > looked && !watch.Unreadable) Waiting++;
        }
        Changed = changed;
    }

    internal static string CheckChanged(int count) => L.F("Değişenleri kontrol et ({0:N0})", count);
    internal static string ScanAll => L.T("Baştan tara");
    internal bool CanFollow => State == Watching.On || Changed.Count > 0;

    string Seen => Changed.Count > 0 ? L.F("O zamandan beri {0:N0} klasör değişti.", Changed.Count)
        : Gaps + Waiting == 0 ? L.T("O zamandan beri değişen klasör yok.") : "";
    string Unseen => Gaps > 0 ? L.F("{0:N0} klasör izlenemiyor, örneğin harici diskte. Onları da görmek için baştan tara.", Gaps) : "";
    string Unchecked(int count) => count > 0 ? L.F("{0:N0} klasör henüz kontrol edilmedi.", count) : "";
    string Again => Waiting > Never ? L.F("İzlenmediği süre için {0:N0} klasöre yeniden bakılacak.", Waiting - Never) : "";
    static string GoesOn => L.T("RomRedux penceresi kapalıyken arka planda sürer.");
    string Progress => Waiting == 0 ? "" : Line(Never > 0 ? L.F("İlk tarama: {0:N0} / {1:N0} klasör.", Math.Max(0, Watched - Never), Watched)
        : L.F("İzlenmediği süre için kontrol: {0:N0} / {1:N0} klasör.", Math.Max(0, Watched - Waiting), Watched), GoesOn);
    string Scanned => FullUtc is not { } full ? LaterUtc is { } only ? L.F("Son kontrol: {0}", Fmt.When(only.ToLocalTime())) : "" : LaterUtc is { } later
        ? L.F("Son tarama: {0} · tek tek kontrol: {1}", Fmt.When(full.ToLocalTime()), Fmt.When(later.ToLocalTime()))
        : L.F("Son tarama: {0}", Fmt.When(full.ToLocalTime()));

    static string Line(params string[] parts) => string.Join(" ", parts.Where(p => p.Length > 0));

    /// <summary>Under the answer itself: how old it is and what it cannot know.</summary>
    internal string Status => Scanned + Environment.NewLine + (State == Watching.On ? Line(Seen, Unchecked(Never), Again, Waiting > 0 ? GoesOn : "", Unseen)
        : Line(Changed.Count > 0 ? Seen : "", Unchecked(Never), L.T("Klasörler izlenmiyor. Sonraki değişiklikleri görmek için baştan tara.")));

    /// <summary>On the Memory page: whether the folders are being watched and, if not, why.</summary>
    internal string WatchLine => State switch
    {
#if !MAC && !LINUX
        Watching.Off => L.F("İzleme kapalı. Ayarlar sekmesindeki “{0}” ile açabilirsin.", FolderWatch.Option),
#endif
        Watching.Stopped => L.T("İzleme çalışmıyor: RomRedux arka planda açık değil. Bu pencereyi kapatınca yeniden başlar."),
        Watching.Starting => L.T("İzleme başlıyor…"),
        Watching.On => Line(L.F("İzleniyor: {0:N0} klasör.", Watched), Progress, Scanned.Length > 0 ? Scanned + "." : "", Seen, Unseen),
        _ => "",
    };
}
