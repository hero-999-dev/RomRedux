namespace RomRedux;

/// <summary>Current view in bytes, including any visibly dated previous measurements. Formatted table cells also contain historical savings,
/// which must never be added to what can still be freed.</summary>
sealed class SelectionPreview
{
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);
    readonly record struct Reading(long? Size, long? Gain, GainEstimates? Gains = null, bool FromScan = false)
    {
        internal long? For(Algorithm method) => Gains == null ? Gain : Gains.For(method);
    }
    readonly Dictionary<string, Reading> readings = new(Paths);
    public Algorithm Method { get; set; } = GainEstimates.Methods[0];

    public static string CheckHint => L.T("Kutularla seçim yap. Üst klasör işaretliyse içindekiler de işlenir.");
    public static string AutoHint => L.T("Açıksa kayıtlı hedefler açılışta yeniden ölçülür. Büyük klasörlerde bu işlem uzun sürebilir.");
    public static string SavedHint => L.T("Önceki ölçümler gösteriliyor. Değişiklikleri denetlemek için Ölç’e bas.");
    public static string Status(Measurement item) => StatusAt(item.MeasuredUtc.ToLocalTime());
    public static string StatusAt(DateTime localTime) => L.F("Son ölçüm · {0}", Fmt.When(localTime));
    public static string GainHint => L.T("Tahmin seçili yönteme ve dosya örneklerine dayanır. Gerçek kazanç farklı olabilir.");
    public static string Rescan => L.T("Bu yöntem için tahmini görmek üzere yeniden tara.");
    public static string ScanStatus(long? gain) => gain is long n
        ? L.F("taramadan · tahmini ≈ {0}", Fmt.Bytes(n)) : L.T("Ölç ile güncelle");
    public IEnumerable<(string Path, string Status)> ScanRows()
    {
        foreach (var (path, reading) in readings)
            if (reading.FromScan) yield return (path, ScanStatus(reading.For(Method)));
    }

    readonly HashSet<string> historical = new(Paths);
    public bool IncludesHistory(IEnumerable<string> paths) => historical.Count != 0 && Roots(paths).Any(historical.Contains);
    public void Restore(string path, Measurement entry)
    {
        readings[path] = new(entry.Size, null, entry.Gains);
        historical.Add(path);
    }

    // Refresh only saved local targets, never relative paths or a disconnected Windows network share.
    public static List<string> Restored(List<string> paths)
    {
        if (paths.Count == 0) return [];
        return paths.Where(path => Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal)
            && (!OperatingSystem.IsWindows() || new DriveInfo(Path.GetPathRoot(path)!).DriveType is DriveType.Fixed or DriveType.Removable)).ToList();
    }

    public void Remember(Suggestion s)
    {
        historical.Remove(s.Path);
        readings[s.Path] = s.NeedsEstimate ? new(s.Logical, null, FromScan: true)
            : new(s.Logical, s.EstimatedGain, s.Gains, true);
    }

    public void Remember(TargetResult r, string action, bool cancelled)
    {
        historical.Remove(r.Path);
        long? gain = cancelled || r.Failed > 0 ? null : action == "compress" ? 0 : r.EstimatedGain;
        readings[r.Path] = r.Unavailable ? new(null, null)
            : new(r.Logical, gain, gain != null && action != "compress" ? r.Gains : null);
    }

    public void StartMeasurement(IReadOnlyList<string> paths)
    {
        foreach (string path in paths) Forget(path);
        // Measuring just a child cannot verify a previously measured parent (or
        // vice versa). Label other overlapping totals until checked in full.
        foreach (string key in readings.Keys)
            if (paths.Any(path => Overlap(key, path))) historical.Add(key);
    }

    public void Forget(string path)
    {
        historical.Remove(path);
        readings.Remove(path);
    }

    // Changes inside a folder invalidate both its own estimate and any overlapping readings.
    public static bool Overlap(string a, string b)
    {
        a = Path.TrimEndingDirectorySeparator(a);
        b = Path.TrimEndingDirectorySeparator(b);
        if (a.Length > b.Length) (a, b) = (b, a);
        return b.StartsWith(a, Native.PathComparison) &&
            (b.Length == a.Length || Path.EndsInDirectorySeparator(a) || b[a.Length] == Path.DirectorySeparatorChar);
    }

    // A checked parent already includes its children. Keep individual rows so unchecking the parent
    // immediately reveals the children's own totals. Writes use these same non-overlapping roots.
    public static List<string> Roots(IEnumerable<string> paths)
    {
        var unique = new Dictionary<string, string>(Paths);
        foreach (string path in paths) unique.TryAdd(Path.TrimEndingDirectorySeparator(path), path);
        var roots = new List<string>();
        foreach (var (key, path) in unique)
        {
            string? parent = Path.GetDirectoryName(key);
            while (!string.IsNullOrEmpty(parent) && !unique.ContainsKey(parent)) parent = Path.GetDirectoryName(parent);
            if (string.IsNullOrEmpty(parent)) roots.Add(path);
        }
        return roots;
    }

    // Keep the first checked volume visible in the compact, one-row disk strip.
    public static string[] Volumes(IEnumerable<string> paths) =>
        paths.Where(Path.IsPathFullyQualified).Select(Native.VolumeOf).Distinct(Paths).ToArray();

    public static int Rank(string root, string[] volumes)
    {
        int index = Array.FindIndex(volumes, v => Paths.Equals(Path.TrimEndingDirectorySeparator(v),
            Path.TrimEndingDirectorySeparator(root)));
        return index < 0 ? int.MaxValue : index;
    }

    public (string Count, string Size, string Gain) Summary(IReadOnlyList<string> paths, int rows, bool measuring)
    {
        string count = $"{paths.Count:N0} / {rows:N0}";
        if (paths.Count == 0) return (count, "–", "–");
        long size = 0;
        long? gain = 0;
        string pending = measuring ? L.T("ölçülüyor…") : L.T("Ölç ile güncelle");
        foreach (string path in Roots(paths))
        {
            // A partial sum could be mistaken for the total. Show a prompt until all rows are known.
            if (!readings.TryGetValue(path, out var reading)) return (count, "–", pending);
            if (reading.Size is not long measured) return (count, "–", "–");
            long? selected = reading.For(Method);
            if (measured < 0 || measured > long.MaxValue - size || selected > long.MaxValue - gain)
                return (count, "–", pending);
            size += measured;
            gain += selected;
        }
        return (count, Fmt.Bytes(size), gain is long bytes ? $"≈ {Fmt.Bytes(bytes)}" : pending);
    }
}
