using System.Globalization;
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
    public bool Write(string file)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            using var writer = new StreamWriter(file, false, new UTF8Encoding(false));
            writer.WriteLine($"admin\t{(Elevated ? 1 : 0)}");
            foreach (var (drive, before, after) in Free)
                writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"free\t{drive}\t{before}\t{after}"));
            foreach (var (target, files) in Failed)
            {
                writer.WriteLine($"target\t{target}");
                foreach (Failure f in files) writer.WriteLine($"fail\t{f.Reason}\t{f.Path}");
            }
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
            foreach (string line in File.ReadLines(file))
            {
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
            return report;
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
public sealed class Memory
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

    public static Memory Load(string? file = null)
    {
        string path = file ?? Locate();
        var memory = new Memory();
        if (File.Exists(path))
        {
            try
            {
                string json = File.ReadAllText(path);
                memory = JsonSerializer.Deserialize<Memory>(json, Options) ?? new Memory();
                // A memory written before 0.5.0 has no language at all, and those copies spoke only Turkish:
                // an update keeps them in Turkish instead of switching to the system's language.
                if (!json.Contains("\"Language\"", StringComparison.Ordinal)) memory.Language = "tr";
            }
            catch (JsonException)
            {
                // Keep the unreadable file for the owner instead of overwriting it at the next save.
                File.Copy(path, path + ".bad", true);
                HandBack?.Invoke(path + ".bad");
            }
        }
        memory.Targets ??= [];
        memory.Excluded ??= [];
        memory.History ??= [];
        memory.Suggestions ??= [];
        memory.file = path;
        return memory;
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, file, true);
            HandBack?.Invoke(file);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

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

    // The name comes from this app, yet the memory file can be edited by hand: never leave the reports folder.
    string ReportFile(string run) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file)!, "reports", System.IO.Path.GetFileName(run) + ".txt");

    /// <summary>Writes the report of a run that ended at <paramref name="when"/> and returns the run's name.</summary>
    public string SaveReport(DateTime when, string action, RunReport report)
    {
        string name = $"{when:yyyyMMdd-HHmmss}-{action}", run = name;
        for (int n = 2; File.Exists(ReportFile(run)); n++) run = $"{name}-{n}";
        if (report.Write(ReportFile(run)))
        {
            HandBack?.Invoke(System.IO.Path.GetDirectoryName(ReportFile(run))!);
            HandBack?.Invoke(ReportFile(run));
        }
        return run;
    }

    public RunReport? LoadReport(string run) => run.Length == 0 ? null : RunReport.Read(ReportFile(run));

    public void DeleteReport(string run)
    {
        if (run.Length == 0) return;
        try { File.Delete(ReportFile(run)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Forgets every run: the history lines and every report file. The list, the protected folders and the files
    /// themselves stay as they are. Returns how many reports could not be deleted.
    /// </summary>
    public int ClearHistory()
    {
        History.Clear();
        int left = 0;
        string folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file)!, "reports");
        if (!Directory.Exists(folder)) return 0;
        foreach (string report in Directory.EnumerateFiles(folder, "*.txt"))
        {
            try { File.Delete(report); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left++; }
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
            string probe = System.IO.Path.Combine(folder, ".romredux-probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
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
