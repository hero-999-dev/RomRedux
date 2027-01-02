using System.Text;

namespace RomRedux;

// Count current bytes by timestamp, not bytes "lost". Copies can retain their
// timestamps and a writable open alone may remove WOF without changing mtime.
// The existing protected inventory supplies every field. No samples or file list.
internal sealed class FileActivity
{
    readonly long since;

    /// <summary>Takes up the figures of an earlier look.</summary>
    internal FileActivity(long newBytes, long editedBytes, long recentCandidates, int unknown) =>
        (NewBytes, EditedBytes, RecentCandidates, Unknown) = (newBytes, editedBytes, recentCandidates, unknown);

    internal long NewBytes { get; private set; }
    internal long EditedBytes { get; private set; }
    internal long RecentCandidates { get; private set; }
    internal int Unknown { get; private set; }

    internal FileActivity(DateTime local)
    {
        DateTime utc = local.ToUniversalTime();
#if MAC || LINUX
        since = new DateTimeOffset(utc).ToUnixTimeSeconds();
#else
        since = utc.ToFileTimeUtc();
#endif
    }

    internal void Include(FileVersion version, long length, bool candidate)
    {
        if (version.Id == default || version.Length != length || length < 0) { Unknown++; return; }
        if (version.Created > since) NewBytes += length;
        else if (version.Written > since) EditedBytes += length;
        else
        {
            if (version.Written <= 0) Unknown++;
            return;
        }
        if (candidate) RecentCandidates += length;
    }
}

// One comparison per currently listed, accessible root. History provides numbers,
// never a path for enumeration or a destination for I/O.
internal sealed class SpaceReview
{
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);
    internal sealed record Row(TargetResult Current, HistoryEntry Previous, bool Comparable)
    {
        internal long? DiskChange => Comparable && Native.PerFileSizes ? Current.DiskBefore - Previous.After : null;
        internal long? LogicalChange => Comparable && Previous.LogicalBytes is >= 0 and long bytes
            ? Current.Logical - bytes : null;
        internal long? SavingsChange => LogicalChange is long logical && DiskChange is long disk
            ? Savings.Clamp((decimal)logical - disk) : null;
        internal int? PackedChange => Comparable && Previous.PackedFiles is >= 0 and int count && count <= Previous.Files
            ? Current.AlreadyCompressed - count : null;
    }

    internal IReadOnlyList<Row> Rows { get; }
    internal string Summary { get; }

    /// <summary>What came back, in one sentence.</summary>
    internal string Headline { get; }
    /// <summary>One line per target that takes more room than after its last compression, the largest first.</summary>
    internal string Grown { get; } = "";
    /// <summary>What there is to do about it, and what the answer leaves out.</summary>
    internal string Note { get; } = "";
    internal string Brief => string.Join(Environment.NewLine, new[] { Headline, Note }.Where(s => s.Length > 0));
    internal bool CanRecompress => Rows.Any(r => r.Current.LooseFiles > 0);
    internal static string Filter => L.T("Hedeflerde ara");
    internal static string Growing => L.T("Büyüyen klasörler");
    internal static string More => L.T("Ayrıntılar");
    internal static string Less => L.T("Ayrıntıları gizle");
    internal static string Again => L.T("Yeniden sıkıştır");
    internal static string Title => L.T("Ne geri doldu?");
    internal static string Hint => L.T("Sıkıştırarak kazandığın yer duruyor mu, hangi klasör büyüdü? Yalnızca bakar, dosyaları değiştirmez.");
    static string Signed(long n) => (n > 0 ? "+" : "") + Fmt.Bytes(n);
    /// <summary>The growing folders, below the ones an offer waits for.</summary>
    internal string WithOffers(IReadOnlyList<IdleOffer> offers) => offers.Count == 0 ? Grown
        : string.Join(Environment.NewLine, [IdleSavings.NoticeOf(offers), .. offers.Select(o => (o.Gain is long gain ? "≈ " + Fmt.Bytes(gain) + "   " : "") + o.DisplayPath),
            .. Grown.Length > 0 ? new[] { "", Growing + ":", Grown } : []]);
    internal static string Name(string path) => new(path.Select(c => char.IsControl(c) ? ' ' : c).ToArray());

    /// <summary>The latest record of every path, and the listed targets whose latest record is a finished compression.</summary>
    internal static (Dictionary<string, HistoryEntry> Last, HashSet<string> Listed) Listed(Memory memory)
    {
        var last = new Dictionary<string, HistoryEntry>(Paths);
        foreach (var h in memory.History)
            if (!h.UnfinishedRepeat) last[h.Path] = h;
        // Count omitted entries without probing them again or showing their paths.
        // Selection is authoritative. History alone may never trigger a file lookup.
        var listed = memory.Targets.Where(path => last.TryGetValue(path, out var h) &&
            h is { Action: "compress", Cancelled: false }).ToHashSet(Paths);
        return (last, listed);
    }

    /// <summary>The folders this review compares, each with the key of its last compression. Small ones first, so that a look at all
    /// of them soon has something to show.</summary>
    internal static Dictionary<string, string> Keys(Memory memory)
    {
        var (last, listed) = Listed(memory);
        return SelectionPreview.Roots(listed.Where(Path.IsPathFullyQualified)).OrderBy(p => last[p].Files).ToDictionary(p => p, p => IdleReference.KeyOf(last[p]), Paths);
    }

    /// <summary>Whether the folder is still the same one with the same protected parts.</summary>
    internal static bool Same(TargetResult current, HistoryEntry old) =>
        current.Scope != null && (old.Scope is null || old.Scope == current.Scope);

    internal static SpaceReview Measure(Memory memory, Engine engine, List<string> candidates, CancellationToken ct)
    {
        var (rows, listed) = Look(memory, engine, candidates, ct);
        return new SpaceReview(memory, rows, listed - rows.Count);
    }

    /// <summary>Reads the folders and compares each with its last compression. Writes nothing.</summary>
    internal static (List<Row> Rows, int Listed) Look(Memory memory, Engine engine, List<string> candidates, CancellationToken ct)
    {
        var (last, listed) = Listed(memory);
        var since = new Dictionary<string, DateTime>(Paths);
        DateTime now = DateTime.Now;
        foreach (string path in candidates)
        {
            if (!listed.Contains(path) || !Path.IsPathFullyQualified(path)) continue;
            var h = last[path];
            if (h.After >= 0 && h.Files >= 0 && h.When.Year >= 2000 && h.When <= now) since[path] = h.When;
        }
        var measured = engine.Review(SelectionPreview.Roots(since.Keys), ct, since);
        ct.ThrowIfCancellationRequested();
        List<Row> rows = [];
        foreach (var current in measured)
        {
            if (!since.ContainsKey(current.Path) || current.Unavailable) continue;
            var old = last[current.Path];
            rows.Add(new Row(current, old, Same(current, old)));
        }
        return (rows, listed.Count);
    }

    /// <summary>How much of the growth is compression that went, for example with a game update, and how much is more data.
    /// Empty when no compression went or an older record does not tell the two apart.</summary>
    static string Cause(List<Row> grown, List<Row> all)
    {
        if (grown.Count == 0 || grown.Any(r => r.DiskChange == null || r.SavingsChange == null)) return "";
        decimal lost = grown.Sum(r => (decimal)Math.Min(r.DiskChange!.Value, Math.Max(0, -r.SavingsChange!.Value)));
        // A compressed file moved to another listed folder kept its saving: what one folder lost, the other gained.
        lost = Math.Max(0, lost - all.Sum(r => (decimal)Math.Max(0, r.SavingsChange ?? 0)));
        decimal rest = grown.Sum(r => (decimal)r.DiskChange!.Value) - lost;
        return lost == 0 ? ""
            : rest == 0 ? L.T("Tamamı kaybolan sıkıştırma: dosyalar yeniden yazılmış, örneğin bir oyun güncellenmiş, ya da yerlerine başka dosyalar gelmiş olabilir.")
            : L.F("Bunun {0} kadarı kaybolan sıkıştırma, {1} kadarı yeni ya da büyüyen dosyalar.", Fmt.Bytes(Savings.Clamp(lost)), Fmt.Bytes(Savings.Clamp(rest)));
    }

    // The volume total is only meaningful for one common baseline on that
    // volume. Never query a drive whose name came from a report.
    static IEnumerable<string> Volumes(Memory memory, List<Row> rows)
    {
        if (rows.Count == 0) yield break;
        var runs = rows.Select(r => r.Previous.Run).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        if (runs.Length != 1 || string.IsNullOrEmpty(runs[0])) yield break;
        var report = memory.LoadReport(runs[0]);
        if (report == null) yield break;
        foreach (string volume in rows.Select(r => Native.VolumeOf(r.Current.Path)).Distinct(Paths))
        {
            var samples = report.Free.Where(f => Paths.Equals(f.Drive, volume)).Take(2).ToArray();
            if (samples.Length != 1 || samples[0].After <= 0) continue;
            long free;
            try
            {
                var drive = new DriveInfo(volume);
                if (samples[0].After > drive.TotalSize) continue;
                free = drive.AvailableFreeSpace;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { continue; }
            yield return L.F("Tüm sürücüde boş alan ({0})  {1} → {2}", Name(volume),
                Fmt.Bytes(samples[0].After), Fmt.Bytes(free));
        }
    }

    internal SpaceReview(Memory memory, List<Row> rows, int omitted)
    {
        Rows = rows.OrderByDescending(r => r.DiskChange ?? r.LogicalChange ?? long.MinValue)
            .ThenByDescending(r => r.Current.Loose).ToArray();
        var body = new StringBuilder();
        var same = rows.Where(r => r.Comparable).ToList();
        if (same.Count == 0)
        {
            Headline = Summary = L.T("Karşılaştırılabilir kayıt yok. Hedef veya koruma kapsamı değişmiş olabilir.");
            return;
        }
        // Without the room each file takes, only the growth of the files themselves is known.
        static long Growth(Row r) => r.DiskChange ?? (Native.PerFileSizes ? 0 : r.LogicalChange ?? 0);
        var grown = same.Where(r => Growth(r) > 0).OrderByDescending(Growth).ToList();
        string sum = Fmt.Bytes(Savings.Clamp(grown.Sum(r => (decimal)Growth(r))));
        // A file moved from one listed folder to another fills no room, so what the others gave back is taken off.
        decimal shrunk = -same.Where(r => Growth(r) < 0).Sum(r => (decimal)Growth(r));
        decimal net = grown.Sum(r => (decimal)Growth(r)) - shrunk;
        string moved = grown.Count == 0 || shrunk == 0 ? ""
            : L.F("Küçülen klasörler {0} boşalttı, büyüyenler {1} doldurdu.", Fmt.Bytes(Savings.Clamp(shrunk)), sum);
        sum = Fmt.Bytes(Savings.Clamp(net));
        Headline = grown.Count == 0 ? L.T("Son sıkıştırmadan beri büyüyen klasör yok.")
            : net <= 0 ? L.T("Son sıkıştırmadan beri klasörler toplamda büyümedi.")
            : Native.PerFileSizes ? L.F("Son sıkıştırmadan beri {0} geri doldu.", sum)
            : L.F("Son sıkıştırmadan beri klasörler {0} büyüdü.", sum);
        Grown = string.Join(Environment.NewLine, grown.Select(r => Signed(Growth(r)) + "   " + Name(r.Current.Path)));
        int apart = omitted + rows.Count - same.Count;
        string aside = apart > 0
            ? L.F("Ayrı karşılaştırılamayan hedefler  {0:N0} (iç içe, erişilemiyor veya kapsam değişti)", apart) : "";
        long loose = rows.Sum(r => (long)r.Current.LooseFiles);
        string todo = loose == 0 ? L.T("Yeniden sıkıştırılacak dosya yok.")
            : L.F("Yeniden sıkıştırma adayı  {0:N0} dosya · {1}", loose,
                Fmt.Bytes(Savings.Clamp(rows.Sum(r => (decimal)r.Current.Loose))));
        Note = string.Join(Environment.NewLine, new[] { moved, Cause(grown, same), todo, aside }.Where(s => s.Length > 0));
        long Total(Func<Row, long> field) => Savings.Clamp(same.Sum(row => (decimal)field(row)));
        string first = Fmt.When(same.Min(r => r.Previous.When)), last = Fmt.When(same.Max(r => r.Previous.When));
        body.AppendLine(L.F("Son sıkıştırmaya göre  ·  {0:N0} hedef  ·  {1}", same.Count,
            first == last ? first : first + " – " + last));
        bool known = same.All(r => r.LogicalChange.HasValue);
        if (Native.PerFileSizes) body.AppendLine(L.F("Diskteki değişim  {0}", Signed(Total(r => r.DiskChange!.Value))));
        if (known) body.AppendLine(L.F("Dosya boyutlarındaki değişim  {0}", Signed(Total(r => r.LogicalChange!.Value))));
        else body.Append(L.T("Toplam boyut")).Append("  ").AppendLine(Fmt.Bytes(Total(r => r.Current.Logical)));
        if (known && Native.PerFileSizes)
            body.Append(L.T("Disk tasarrufundaki değişim")).Append("  ").AppendLine(Signed(Total(r => r.SavingsChange!.Value)));
        if (!known) body.AppendLine(L.T("Eski kayıtlarda dosyaların toplam boyutu bilinmiyor."));
        body.AppendLine(L.F("Dosya sayısı  {0:N0} → {1:N0}", Total(r => r.Previous.Files), Total(r => r.Current.Files)));
        body.AppendLine(same.All(r => r.PackedChange.HasValue)
            ? L.F("Sıkıştırılmış görünen dosyalar  {0:N0} → {1:N0}", Total(r => r.Previous.PackedFiles!.Value), Total(r => r.Current.AlreadyCompressed))
            : L.F("Sıkıştırılmış görünen dosyalar  {0:N0}", Total(r => r.Current.AlreadyCompressed)));
#if LINUX
        body.AppendLine(L.T("Btrfs tek tek dosyaların fiziksel kazancını güvenilir biçimde bildirmiyor."));
#endif
        foreach (string line in Volumes(memory, same)) body.AppendLine(line);
        body.AppendLine();
        body.AppendLine(L.F("Yeniden sıkıştırma adayı  {0:N0} dosya · {1}",
            Total(r => r.Current.LooseFiles), Fmt.Bytes(Total(r => r.Current.Loose))));
        body.AppendLine(L.F("Adaylar içinde yeni veya değişmiş görünen  {0}", Fmt.Bytes(Total(r => r.Current.Activity?.RecentCandidates ?? 0))));
        body.AppendLine(L.F("Dosya tarihlerine göre yeni {0} · sonradan yazılmış {1}",
            Fmt.Bytes(Total(r => r.Current.Activity?.NewBytes ?? 0)), Fmt.Bytes(Total(r => r.Current.Activity?.EditedBytes ?? 0))));
        body.AppendLine();
        body.AppendLine(L.T("Aday boyutu dosyaların tamamını gösterir. Tahmini kazanç için Sıkıştır sekmesinde Ölç’e bas."));
        body.AppendLine();
        body.AppendLine(L.T("Tarihler ve boyutlar hangi programın yazdığını göstermez. Sürücüdeki değişime diğer klasörler, arama indeksleri ve çöp kutusu da dahildir."));
        body.AppendLine();
        if (OperatingSystem.IsWindows())
            body.AppendLine(L.T("Salt okunur arama WOF sıkıştırmasını korur. Yazma yetkisiyle açmak, içerik değişmese bile sıkıştırmayı kaldırabilir."));
        body.AppendLine(L.T("Yalnızca erişilebilen dosyalar sayılır. Kopyalar, silmeler ve koruma değişiklikleri sonucu etkileyebilir."));
        if (same.Any(r => r.Current.Activity is { Unknown: > 0 }))
            body.AppendLine(L.T("Bazı dosyaların tarihleri okunamadı."));
        if (same.Any(r => r.Previous.Scope is null))
            body.AppendLine(L.T("Eski kayıtlar için karşılaştırma yalnızca klasör yoluna dayanır."));
        if (aside.Length > 0) body.AppendLine(aside);
        Summary = body.ToString().TrimEnd();
    }

    /// <summary>The text behind Details: everything, or only the targets that match the search.</summary>
    internal string Full(string? filter = null) => string.IsNullOrWhiteSpace(filter)
        ? Summary + Environment.NewLine + Environment.NewLine + Details() : Details(filter);

    // Searching here only filters the already collected folder summaries.
    internal string Details(string? filter = null)
    {
        var body = new StringBuilder();
        foreach (var row in Rows.Where(r => r.Comparable))
        {
            var r = row.Current;
            if (!string.IsNullOrWhiteSpace(filter) &&
                !r.Path.Contains(filter.Trim(), StringComparison.CurrentCultureIgnoreCase)) continue;
            if (body.Length > 0) body.AppendLine();
            body.AppendLine(Name(r.Path));
            body.Append(Fmt.When(row.Previous.When));
            if (row.DiskChange is long d) body.Append("   ·   ").Append(L.F("Diskteki değişim  {0}", Signed(d)));
            if (row.LogicalChange is long b) body.Append("   ·   ").Append(L.F("Dosya boyutlarındaki değişim  {0}", Signed(b)));
            body.AppendLine();
            body.Append(L.F("Dosya sayısı  {0:N0} → {1:N0}", row.Previous.Files, r.Files));
            body.Append("   ·   ").AppendLine(row.PackedChange.HasValue
                ? L.F("Sıkıştırılmış görünen dosyalar  {0:N0} → {1:N0}", row.Previous.PackedFiles!.Value, r.AlreadyCompressed)
                : L.F("Sıkıştırılmış görünen dosyalar  {0:N0}", r.AlreadyCompressed));
            if (row.SavingsChange is long gain)
                body.Append(L.T("Disk tasarrufundaki değişim")).Append("  ").AppendLine(Signed(gain));
            body.AppendLine(L.F("Yeniden sıkıştırma adayı  {0:N0} dosya · {1}", r.LooseFiles, Fmt.Bytes(r.Loose)));
            body.AppendLine(L.F("Dosya tarihlerine göre yeni {0} · sonradan yazılmış {1}",
                Fmt.Bytes(r.Activity?.NewBytes ?? 0), Fmt.Bytes(r.Activity?.EditedBytes ?? 0)));
        }
        return body.Length == 0 ? L.T("Eşleşen hedef yok.") : body.ToString().TrimEnd();
    }
}
