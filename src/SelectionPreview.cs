namespace RomRedux;

/// <summary>Current view in bytes, including any visibly dated previous measurements. Formatted table cells also contain historical savings,
/// which must never be added to what can still be freed.</summary>
sealed class SelectionPreview
{
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);
    readonly record struct Reading(long? Size, long? Disk, long? Gain, GainEstimates? Gains = null, bool FromScan = false,
        Algorithm? Used = null, bool LeftOut = false)
    {
        // Just compressed: nothing is left for that method, but another one has not been estimated.
        internal long? For(Algorithm method) =>
            Gains != null ? Gains.For(method) : Used is { } used && used != method ? null : Gain;
    }
    readonly Dictionary<string, Reading> readings = new(Paths);
    public Algorithm Method { get; set; } = GainEstimates.Methods[0];
    /// <summary>False until a method is picked in the window. Method is then the one remembered, for Suggestions and repeats only.</summary>
    public bool Chosen { get; set; } = true;
    public static string ChooseFirst => L.T("Önce bir sıkıştırma yöntemi seç.");

    public static string CheckHint => L.T("Kutularla seçim yap. Üst klasör işaretliyse içindekiler de işlenir.");
    public static string AutoHint => L.T("Listedeki klasörler açılışta yeniden ölçülür. Büyük klasörlerde uzun sürebilir.");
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
        readings[path] = new(entry.Size, entry.Disk, null, entry.Gains);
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
        readings[s.Path] = s.NeedsEstimate ? new(s.Logical, s.OnDisk, null, FromScan: true)
            : new(s.Logical, s.OnDisk, s.EstimatedGain, s.Gains, true);
    }

    // Targets that are not on the computer now. They stay in the list, because a drive may come back, but nothing counts them.
    readonly HashSet<string> missing = new(Paths);
    public int Missing => missing.Count;
    public bool IsMissing(string path) => missing.Contains(path);
    /// <summary>Why a target shrank to almost nothing. Such a figure looks like a fault in the measuring, and is none.</summary>
    internal static string? HollowNote(IEnumerable<TargetResult> results) =>
        results.Where(r => r.DiskBefore >= 50L << 20 && r.DiskAfter * 20 <= r.DiskBefore).MaxBy(r => r.DiskBefore) is { } most
            ? L.F("{0}: {1} → {2} doğru. İçindeki verinin neredeyse tamamı boşluk ya da tekrardı; dosyalar eksiksiz duruyor.",
                Path.GetFileName(most.Path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : most.Path, Fmt.Bytes(most.DiskBefore), Fmt.Bytes(most.DiskAfter))
            : null;

    /// <summary>What the window showed as the saving of each target for this method. Targets without an estimate are left out.</summary>
    internal Dictionary<string, long> Expected(IEnumerable<string> paths, Algorithm method)
    {
        var found = new Dictionary<string, long>(Paths);
        if (!Native.PerFileSizes) return found; // there is no real saving to put beside it
        foreach (string path in paths)
            if (readings.TryGetValue(path, out var r) && !r.LeftOut && r.Used == null && r.Disk is >= 0 and long disk && r.For(method) is long gain)
                found[path] = Math.Clamp(gain, 0, disk);
        return found;
    }

    /// <summary>The estimate beside what the run really saved, or null without an estimate or after a stopped run.</summary>
    internal static string? EstimateNote(IReadOnlyList<HistoryEntry> run)
    {
        var known = run.Where(h => h is { Action: "compress", Estimated: >= 0 }).ToList();
        if (known.Count == 0 || run.Any(h => h.Cancelled)) return null;
        string expected = Fmt.Bytes(Savings.Clamp(known.Sum(h => (decimal)h.Estimated!.Value))),
            real = Fmt.Bytes(Savings.Clamp(known.Sum(h => (decimal)h.Before - h.After)));
        return known.Count == run.Count ? L.F("Tahmini kazanç ≈ {0} · gerçek kazanç {1}", expected, real)
            : L.F("Tahmini kazanç ≈ {0} · gerçek kazanç {1} (önceden ölçülen {2:N0} hedefte)", expected, real, known.Count);
    }

    public static string NotFound => L.T("Bulunamadı");
    public string? MissingNote => missing.Count == 0 ? null : L.F("Listedeki {0:N0} hedef bulunamadı, sayılara katılmıyor.", missing.Count);

    /// <summary>Which targets are not there. A folder this user may not open is there; a network path is never asked.</summary>
    public static List<string> FindMissing(IEnumerable<string> targets) => targets.Where(path =>
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try
        {
            if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network) return false;
            _ = File.GetAttributes(path);
            return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }).ToList();

    /// <summary>Takes over what a look at these targets found. Returns the ones that went missing or came back.</summary>
    public List<string> SetMissing(IReadOnlyList<string> targets, IReadOnlyCollection<string> gone)
    {
        var now = new HashSet<string>(gone, Paths);
        var changed = targets.Where(path => now.Contains(path) != missing.Contains(path)).ToList();
        foreach (string path in changed)
        {
            Forget(path);
            if (now.Contains(path)) missing.Add(path); else missing.Remove(path);
        }
        return changed;
    }

    public static bool Same(string a, string b) => Paths.Equals(a, b);

    /// <summary>The target has left the list.</summary>
    public void Drop(string path)
    {
        Forget(path);
        missing.Remove(path);
    }

    int LeftOut(IEnumerable<string> paths) => Roots(paths).Count(p => readings.TryGetValue(p, out var reading) && reading.LeftOut);

    /// <summary>What the totals do not include, or null when every checked target is in them.</summary>
    public string? LeftOutNote(IEnumerable<string> paths)
    {
        int count = LeftOut(paths);
        return count == 0 ? null : L.F("Listedeki {0:N0} hedef okunamadı, toplama katılmadı.", count);
    }

    public void Remember(TargetResult r, string action, bool cancelled)
    {
        historical.Remove(r.Path);
        long? gain = cancelled || r.Failed > 0 ? null : action == "compress" ? 0 : r.EstimatedGain;
        // Looked at and nothing could be read: one such target must not hide the totals of all the others.
        bool unread = !cancelled && (r.Unavailable || action == "measure" && gain == null);
        readings[r.Path] = r.Unavailable || unread ? new(null, null, null, LeftOut: unread)
            : new(r.Logical, r.DiskAfter, gain, gain != null && action != "compress" ? r.Gains : null,
                Used: action == "compress" ? Method : null);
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

    /// <summary>What to ask before several targets are compressed in one go. One target needs no question.</summary>
    public string? CompressQuestion(IReadOnlyList<string> paths)
    {
        int targets = Roots(paths).Count;
        if (targets < 2) return null;
        string method = Method.ToString().ToUpperInvariant();
        var (_, size, gain) = Summary(paths, 0, false);
        // These are compressed too, so a total without them must say so.
        int unread = LeftOut(paths);
        return gain.StartsWith('≈') && unread > 0
            ? L.F("{0:N0} hedef {1} yöntemiyle sıkıştırılacak.\n\n{4:N0} hedef tam ölçülemedi: aşağıdaki sayılara katılmadı, ama yine de işlenecek.\n\nDiğerlerinin toplam boyutu {2}, tahmini kazancı {3}.\n\nDevam edilsin mi?", targets, method, size, gain, unread)
            : gain.StartsWith('≈')
            ? L.F("{0:N0} hedef {1} yöntemiyle sıkıştırılacak.\n\nToplam boyut {2}, tahmini kazanç {3}.\n\nDevam edilsin mi?", targets, method, size, gain)
            : L.F("{0:N0} hedef {1} yöntemiyle sıkıştırılacak.\n\nHepsi ölçülmediği için toplam kazanç bilinmiyor. Vazgeçip önce Ölç’e basabilirsin.\n\nYine de devam edilsin mi?", targets, method);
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

    /// <summary>What one method would leave on the disk and save for the checked rows, beside its name in the list.</summary>
    public (string Size, string Saving) Estimate(IReadOnlyList<string> paths, bool measuring, Algorithm method)
    {
        string pending = measuring && paths.Count != 0 ? L.T("ölçülüyor…") : "–";
        decimal disk = 0, saving = 0;
        bool counted = false;
        foreach (string path in Roots(paths))
        {
            // As in the total: no partial sums, except for targets already found unreadable (LeftOutNote).
            if (readings.TryGetValue(path, out var reading) && reading.LeftOut) continue;
            counted = true;
            if (reading.Disk is not long now || now < 0 ||
                reading.For(method) is not long gain) return ("–", pending);
            disk += now;
            saving += Math.Clamp(gain, 0, now);
        }
        if (!counted) return ("–", "–");
        long before = Savings.Clamp(disk), saved = Savings.Clamp(saving);
        return ($"≈ {Fmt.Bytes(before - saved)}", $"≈ {Fmt.Bytes(saved)} ({Fmt.Percent(saved, before)})");
    }

    /// <summary>What the checked targets take on the disk now, all of them or those of one volume. Null until all are known.</summary>
    long? OnDisk(IReadOnlyList<string> paths, string? volume = null)
    {
        decimal disk = 0;
        bool counted = false;
        foreach (string path in Roots(paths))
        {
            if (!readings.TryGetValue(path, out var reading)) return null;
            if (reading.LeftOut) continue;
            if (reading.Disk is not long now || now < 0) return null;
            counted = true;
            if (volume == null || Paths.Equals(Native.VolumeOf(path), volume)) disk += now;
        }
        return counted ? Savings.Clamp(disk) : null;
    }

    public string DiskText(IReadOnlyList<string> paths) => OnDisk(paths) is long disk ? Fmt.Bytes(disk) : "–";

    public static string SizeHint => L.T("Dosyaların sıkıştırılmamış boyutu. Diskte kapladıkları yer daha küçük olabilir.");
    public static string DiskHint => L.T("İşaretli dosyaların diskte gerçekten kapladığı yer.");
    public static string ShareHint => L.T("İşaretliler diskte kapladıkları yerle sayılır. Diğer: işaretli olmayan dosyalar, sistem dosyaları ve okunamayan yerler.");

    /// <summary>
    /// One line per checked volume that accounts for the whole drive, so that the total size, which is counted before
    /// compression, is not taken for used space. Empty while a target is unmeasured or the drive cannot be asked.
    /// </summary>
    public string DiskShare(IReadOnlyList<string> paths, IReadOnlyList<string> shielded)
    {
        var lines = new List<string>();
        foreach (string volume in Volumes(paths).Take(3))
        {
            if (OnDisk(paths, volume) is not long chosen) return "";
            long total, free;
            try
            {
                var drive = new DriveInfo(volume);
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                (total, free) = (drive.TotalSize, drive.AvailableFreeSpace);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { continue; }
            long rest = total - free - chosen;
            // Several names of one file, or a change since the measurement: no line rather than one that does not add up.
            if (rest < 0) continue;
            string name = Path.TrimEndingDirectorySeparator(volume).TrimEnd('\\');
            if (name.Length == 0) name = volume;
            lines.Add(FolderSizes.Total(shielded, volume) is { } kept && kept.Bytes <= rest
                ? L.F("{0} {1} = işaretliler {2} + korunan {3} + diğer {4} + boş {5}", name, Fmt.Bytes(total), Fmt.Bytes(chosen),
                    (kept.Partial ? "≥ " : "") + Fmt.Bytes(kept.Bytes), Fmt.Bytes(rest - kept.Bytes), Fmt.Bytes(free))
                : L.F("{0} {1} = işaretliler {2} + korunan ve diğer {3} + boş {4}", name, Fmt.Bytes(total), Fmt.Bytes(chosen),
                    Fmt.Bytes(rest), Fmt.Bytes(free)));
        }
        return string.Join('\n', lines);
    }

    public (string Count, string Size, string Gain) Summary(IReadOnlyList<string> paths, int rows, bool measuring)
    {
        string count = $"{paths.Count:N0} / {rows - missing.Count:N0}";
        if (paths.Count == 0) return (count, "–", "–");
        long size = 0;
        long? gain = 0;
        bool counted = false;
        string pending = measuring ? L.T("ölçülüyor…") : L.T("Ölç ile güncelle");
        foreach (string path in Roots(paths))
        {
            // A partial sum could be mistaken for the total. Show a prompt until all rows are known.
            if (!readings.TryGetValue(path, out var reading)) return (count, "–", pending);
            if (reading.LeftOut) continue;
            counted = true;
            if (reading.Size is not long measured) return (count, "–", "–");
            long? selected = reading.For(Method);
            if (measured < 0 || measured > long.MaxValue - size || selected > long.MaxValue - gain)
                return (count, "–", pending);
            size += measured;
            gain += selected;
        }
        if (!counted) return (count, "–", "–");
        return (count, Fmt.Bytes(size), !Chosen ? L.T("Yöntem seç") : gain is long bytes ? $"≈ {Fmt.Bytes(bytes)}" : pending);
    }
}
