using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RomRedux;

public sealed class HistoryEntry
{
    public DateTime When { get; set; }
    public string Action { get; set; } = "";
    public string Path { get; set; } = "";
    public string Algorithm { get; set; } = "";
    public long Before { get; set; }
    public long After { get; set; }
    // Older reports have the on-disk total only. Never infer the logical size from it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LogicalBytes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PackedFiles { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; set; }
    public int Files { get; set; }
    public int Changed { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public double Seconds { get; set; }
    public bool Cancelled { get; set; }
    /// <summary>The run this line belongs to, also the name of its report; empty in lines older than the reports.</summary>
    public string Run { get; set; } = "";
}

/// <summary>
/// What a run leaves beside its history lines: whether it ran as administrator, the free space it moved
/// and every file it could not do, with the reason. One text file per run in "reports" beside the memory
/// file, read only when the run is opened in the window, so a long list never weighs on the memory file.
/// </summary>
public sealed class RunReport
{
    public bool Elevated { get; set; }
    public List<(string Drive, long Before, long After)> Free { get; } = [];
    public List<(string Target, List<Failure> Files)> Failed { get; } = [];

    // One fact per line, tab separated: "admin 1", "free drive before after", "target path", "fail reason path".
    internal bool Create(string file, out string digest)
    {
        digest = "";
        try
        {
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            writer.WriteLine($"admin\t{(Elevated ? 1 : 0)}");
            writer.WriteLine($"report\t{Guid.NewGuid():N}");
            foreach (var (drive, before, after) in Free)
                writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"free\t{drive}\t{before}\t{after}"));
            foreach (var (target, files) in Failed)
            {
                writer.WriteLine($"target\t{target}");
                foreach (Failure f in files) writer.WriteLine($"fail\t{f.Reason}\t{f.Path}");
            }
            writer.Flush();
            stream.Position = 0;
            digest = Convert.ToHexString(SHA256.HashData(stream));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Null when the file is missing or cannot be read; lines it does not know are passed over.</summary>
    public static RunReport? Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var report = new RunReport();
            bool header = false;
            foreach (string line in File.ReadLines(file))
            {
                if (!header && line is not ("admin\t0" or "admin\t1")) return null;
                header = true;
                string[] part = line.Split('\t');
                switch (part[0])
                {
                    case "admin" when part.Length == 2:
                        report.Elevated = part[1] == "1";
                        break;
                    case "free" when part.Length == 4
                        && long.TryParse(part[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long before)
                        && long.TryParse(part[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long after):
                        report.Free.Add((part[1], before, after));
                        break;
                    case "target" when part.Length == 2:
                        report.Failed.Add((part[1], []));
                        break;
                    case "fail" when part.Length == 3 && report.Failed.Count > 0:
                        report.Failed[^1].Files.Add(new Failure(part[2], part[1]));
                        break;
                }
            }
            return header ? report : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// What the app remembers about this computer: the chosen folders, the method,
/// the folders it must never enter and every run it made. One JSON file beside the exe.
/// </summary>
public sealed partial class Memory
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Algorithm { get; set; } = nameof(RomRedux.Algorithm.Lzx);
    /// <summary>The window's language, a code from L.Languages; empty follows the system.</summary>
    public string Language { get; set; } = "";
    /// <summary>Light or dark: "" follows the system, "light", "dark".</summary>
    public string Theme { get; set; } = "";
    public List<string> Targets { get; set; } = [];
    public List<string> Excluded { get; set; } = [];
    public List<HistoryEntry> History { get; set; } = [];
    public DateTime? ScanDate { get; set; }
    public List<Suggestion> Suggestions { get; set; } = [];

    string file = "";

    /// <summary>
    /// Set by the Mac and Linux app when it was started with sudo: the memory folder of the user who ran sudo, so the
    /// administrator copy and the normal one keep one list and one history, and how to give a file written there back
    /// to that user, who must still be able to change it afterwards.
    /// </summary>
    public static string? SharedFolder;
    public static Action<string>? HandBack;

    /// <summary>
    /// The history as runs, oldest first: one press of Sıkıştır or Geri aç with every target it took.
    /// Lines carry their run's name; the older ones without a name are told apart by their time.
    /// </summary>
    public List<List<HistoryEntry>> Runs()
    {
        var runs = new List<List<HistoryEntry>>();
        foreach (HistoryEntry h in History)
        {
            List<HistoryEntry>? last = runs.Count > 0 ? runs[^1] : null;
            bool same = last != null && last[0].Action == h.Action && last[0].Run == h.Run
                && (h.Run.Length > 0 || (h.When - last[^1].When).Duration() < TimeSpan.FromSeconds(5));
            if (same) last!.Add(h); else runs.Add([h]);
        }
        return runs;
    }

    internal sealed record ReportProof(NodeId DirectoryId, NodeId FileId, string Hash);
    [JsonInclude] internal Dictionary<string, ReportProof> ReportProofs { get; private set; } = [];
    static readonly Regex RunName = new(@"\A[0-9]{8}-[0-9]{6}-(?:compress|decompress)(?:-[0-9]+)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    string ReportFolder => Path.Combine(Path.GetDirectoryName(file)!, "reports");

    // A name in editable history is not proof of ownership. Resolve the whole
    // path on every read, creation and removal, including the parent directories.
    string? ReportFile(string run, Engine guard)
    {
        if (file.Length == 0 || !RunName.IsMatch(run)) return null;
        string path = Path.Combine(ReportFolder, run + ".txt");
        return guard.IsProtected(path) ? null : path;
    }

    /// <summary>A missing report must never make this entry refer to a different file.</summary>
    public string SaveReport(DateTime when, string action, RunReport report)
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"{when:yyyyMMdd-HHmmss}-{action}");
        string unavailable = "missing-" + Guid.NewGuid().ToString("N");
        using var temporary = operation == null ? BeginOperation() : null;
        if (operation == null || !RunName.IsMatch(name)) return unavailable;
        try
        {
            Engine guard = CreateEngine();
            string folder = ReportFolder;
            if (guard.IsProtected(folder)) return unavailable;
            bool exists = Directory.Exists(folder);
            Directory.CreateDirectory(folder);
            if (guard.IsProtected(folder) || !Native.Identity(folder, false, out var parent, out bool dir, out _) || !dir)
                return unavailable;
            if (!exists) HandBack?.Invoke(folder);
            string run = name;
            for (int n = 2; ; n++)
            {
                string? path = ReportFile(run, guard);
                if (path == null) return unavailable;
                if (!File.Exists(path) && !Directory.Exists(path) && !ReportProofs.ContainsKey(run))
                {
                    if (!report.Create(path, out string hash) || guard.IsProtected(path) ||
                        !Native.Identity(path, false, out var id, out var isDir, out uint links) || isDir || links != 1 ||
                        !Native.Identity(folder, false, out var now, out _, out _) || parent != now) return unavailable;
                    ReportProofs[run] = new(parent, id, hash);
                    HandBack?.Invoke(path);
                    return run;
                }
                run = $"{name}-{n}";
            }
        }
        catch (Exception e) when (StorageFailure(e)) { return unavailable; }
    }

    public RunReport? LoadReport(string run)
    {
        if (string.IsNullOrEmpty(run)) return null;
        try
        {
            string? path = ReportFile(run, CreateEngine());
            if (path == null || !SafeFile(path)) return null;
            // Keep older reports readable, but never assume that they are safe to delete.
            if (ReportProofs.TryGetValue(run, out var proof) && !Matches(path, proof)) return null;
            return RunReport.Read(path);
        }
        catch (Exception e) when (StorageFailure(e)) { return null; }
    }

    static bool Matches(string path, ReportProof? proof)
    {
        if (proof == null) return false;
        bool Same() =>
            Native.Identity(Path.GetDirectoryName(path)!, false, out var parent, out bool dir, out _) &&
            dir && parent == proof.DirectoryId &&
            Native.Identity(path, false, out var id, out bool folder, out uint links) &&
            !folder && links == 1 && id == proof.FileId;
        if (!Same()) return false;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(file)) == proof.Hash && Same();
    }

    // Only process runs being forgotten, never enumerate reports/*.txt. Commit
    // the history first, so that a failed or stale save cannot delete a report.
    public int ClearHistory() => Forget(History.ToList());

    internal int Forget(List<HistoryEntry> selected)
    {
        using var lease = BeginOperation();
        if (lease == null) return -1;
        var before = History;
        var oldProofs = ReportProofs;
        var chosen = selected.ToHashSet();
        History = before.Where(entry => !chosen.Contains(entry)).ToList();
        var remaining = History.Select(h => h.Run).ToHashSet();
        var removed = before.Where(chosen.Contains).Select(h => h.Run)
            .Where(run => RunName.IsMatch(run) && !remaining.Contains(run)).Distinct().ToList();
        ReportProofs = new(oldProofs);
        foreach (string run in removed) ReportProofs.Remove(run);
        if (!Save()) { History = before; ReportProofs = oldProofs; return -1; }

        int left = 0;
        Engine guard = CreateEngine();
        foreach (string run in removed)
        {
            try
            {
                string? path = ReportFile(run, guard);
                if (path == null) { left++; continue; }
                if (!File.Exists(path)) continue;
                if (!oldProofs.TryGetValue(run, out var proof) || !Matches(path, proof) ||
                    guard.IsProtected(path)) { left++; continue; }
                File.Delete(path);
            }
            catch (Exception e) when (StorageFailure(e)) { left++; }
        }
        return left;
    }

    /// <summary>
    /// Beside the exe, one folder per computer: a copy carried on a flash drive keeps each computer's paths and
    /// history apart. A memory from before this sits beside the exe itself and moves, with its reports, into the
    /// folder of the first computer that opens it.
    /// </summary>
    static string Locate()
    {
        if (SharedFolder != null) return System.IO.Path.Combine(SharedFolder, "memory.json");
        // On a Mac the program folder is inside the signed app, and on Linux it belongs to the system.
        string home = AppContext.BaseDirectory;
        string mine = System.IO.Path.Combine(home, DataFolder, Environment.MachineName);
        string file = System.IO.Path.Combine(mine, "memory.json");
        string old = System.IO.Path.Combine(home, "memory.json");
        if (OperatingSystem.IsWindows() && (File.Exists(file) || File.Exists(old) || CanWrite(home)))
        {
            if (!File.Exists(file) && File.Exists(old)) MoveOld(old, mine);
            return File.Exists(old) ? old : file;
        }
        // DoNotVerify: on a new Linux account ~/.local/share may not exist yet, and without it the path comes back empty.
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "RomRedux", "memory.json");
    }

    public const string DataFolder = "RomRedux-Data";

    // When the move cannot be done (a read-only stick, say), the old file stays where it is and is used there.
    static void MoveOld(string old, string mine)
    {
        string reports = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(old)!, "reports");
        string moved = System.IO.Path.Combine(mine, "reports");
        try
        {
            Directory.CreateDirectory(mine);
            if (Directory.Exists(reports) && !Directory.Exists(moved)) Directory.Move(reports, moved);
            File.Move(old, System.IO.Path.Combine(mine, "memory.json"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The memory stayed: its reports go back beside it.
            try { if (!Directory.Exists(reports) && Directory.Exists(moved)) Directory.Move(moved, reports); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
        }
    }

    static bool CanWrite(string folder)
    {
        try
        {
            if (!Engine.SafePath(folder)) return false;
            string probe = Path.Combine(folder, ".romredux-probe-" + Guid.NewGuid().ToString("N"));
            using var marker = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public static class Fmt
{
    // Declared first: the field initializers run in this order and Culture below needs it.
    static readonly Dictionary<string, string> Cultures = new()
    {
        ["tr"] = "tr-TR", ["en"] = "en-GB", ["de"] = "de-DE", ["fr"] = "fr-FR",
        ["it"] = "it-IT", ["es"] = "es-ES", ["pl"] = "pl-PL", ["pt"] = "pt-PT",
    };

    /// <summary>Numbers, dates and sorting in the language in use; Turkish until <see cref="L.Use"/> picks.</summary>
    public static CultureInfo Culture { get; private set; } = Build("tr");

    static string lang = "tr";

    public static void Use(string code)
    {
        lang = code;
        Culture = Build(code);
    }

    // The Mac and Linux builds carry no culture data; there the separators are set by hand.
    static CultureInfo Build(string code)
    {
        try
        {
            CultureInfo found = CultureInfo.GetCultureInfo(Cultures[code]);
            if (found.Name.Length > 0) return found;
        }
        catch (CultureNotFoundException) { }
        var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        NumberFormatInfo n = c.NumberFormat;
        (string dec, string group) = code switch
        {
            "en" => (".", ","),
            "fr" or "pl" => (",", "\u00A0"),
            _ => (",", "."),
        };
        n.NumberDecimalSeparator = n.PercentDecimalSeparator = n.CurrencyDecimalSeparator = dec;
        n.NumberGroupSeparator = n.PercentGroupSeparator = n.CurrencyGroupSeparator = group;
        return CultureInfo.ReadOnly(c);
    }

    /// <summary>A day and time as the list and the history show it.</summary>
    public static string When(DateTime when) => when.ToString(lang switch
    {
        "tr" or "de" or "pl" => "dd.MM.yyyy HH:mm",
        "en" => "yyyy-MM-dd HH:mm",
        _ => "dd/MM/yyyy HH:mm",
    }, CultureInfo.InvariantCulture);

    public static string Bytes(long bytes)
    {
        double size = Math.Abs((double)bytes);
        string sign = bytes < 0 ? "-" : "";
        bool fr = lang == "fr";
        if (size >= 1L << 30) return sign + (size / (1L << 30)).ToString("N2", Culture) + (fr ? " Go" : " GB");
        if (size >= 1L << 20) return sign + (size / (1L << 20)).ToString("N1", Culture) + (fr ? " Mo" : " MB");
        if (size >= 1024) return sign + (size / 1024).ToString("N0", Culture) + (fr ? " Ko" : " KB");
        return sign + size.ToString("N0", Culture) + (fr ? " o" : " B");
    }

    public static string Percent(long part, long whole) => Pct(whole <= 0 ? 0 : 100.0 * part / whole, "N1");

    /// <summary>A share already in percent, written the language's way: "%12,5", "12.5%", "12,5 %".</summary>
    public static string Pct(double value, string format = "0")
    {
        string number = value.ToString(format, Culture);
        return lang switch
        {
            "tr" => "%" + number,
            "de" or "fr" or "es" => number + "\u00A0%",
            _ => number + "%",
        };
    }

    public static string Duration(TimeSpan time)
    {
        (string h, string m, string s) = lang == "tr" ? ("sa", "dk", "sn") : ("h", "min", "s");
        if (time.TotalHours >= 1) return $"{(int)time.TotalHours} {h} {time.Minutes} {m}";
        if (time.TotalMinutes >= 1) return $"{time.Minutes} {m} {time.Seconds} {s}";
        return $"{Math.Max(0, (int)time.TotalSeconds)} {s}";
    }
}
