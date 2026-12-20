using System.Diagnostics;

namespace RomRedux;

/// <summary>
/// Updates may replace compressed files, new files can arrive and previously skipped
/// files may remain plain. These are candidates, not a measure of lost savings.
/// Both the manual button and the optional weekly worker skip compressed files.
/// </summary>
public static class Recompress
{
    /// <summary>Targets on the list whose latest run was a compression and that are still there.</summary>
    public static List<string> Candidates(Memory memory)
    {
        var list = new List<string>();
        var guard = memory.CreateEngine();
        foreach (string path in memory.Targets)
        {
            HistoryEntry? last = memory.History.LastOrDefault(h => string.Equals(h.Path, path, Native.PathComparison));
            if (last is { Action: "compress", Cancelled: false } && Path.IsPathFullyQualified(path)
                && !guard.IsProtected(path) && Engine.SafePath(path)) list.Add(Engine.Normalize(path));
        }
        // Both the weekly worker and the confirmation dialog measure exactly the same non-overlapping set.
        return SelectionPreview.Roots(list);
    }

    /// <summary>The measured targets that hold plain files worth compressing.</summary>
    public static List<TargetResult> Loose(IEnumerable<TargetResult> measured) => measured.Where(r => r.LooseFiles > 0).ToList();

    /// <summary>
    /// Measures the candidates and compresses the loose ones with <paramref name="method"/>, then writes the run into the
    /// memory as the window would. Does nothing while a RomRedux window is open, so two copies never write one memory file.
    /// Returns 0 when it ran or had nothing to do, 1 when it could not.
    /// </summary>
    public static int Headless(Memory memory, Algorithm method, bool elevated)
    {
        string self = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "RomRedux");
        if (Process.GetProcessesByName(self).Length > 1)
        {
            Console.WriteLine("RomRedux is open; the window keeps the memory, nothing was done.");
            return 0;
        }
        using var lease = memory.BeginOperation();
        if (lease == null)
        {
            Console.Error.WriteLine("The protection list could not be verified. No files were processed.");
            return 1;
        }
        List<string> candidates = Candidates(memory);
        if (candidates.Count == 0)
        {
            Console.WriteLine("No target compressed by RomRedux.");
            return 0;
        }
        try
        {
            List<string> loose = Loose(memory.CreateEngine().Measure(candidates, CancellationToken.None)).Select(r => r.Path).ToList();
            if (loose.Count == 0)
            {
                Console.WriteLine($"{candidates.Count} targets, none loosened.");
                return 0;
            }
            var engine = memory.CreateEngine();
            var watch = Stopwatch.StartNew();
            List<TargetResult> results = engine.Compress(loose, method, CancellationToken.None);
            watch.Stop();
            memory.ForgetReadings();
            Record(memory, results, method, engine, watch.Elapsed, new RunReport { Elevated = elevated }, DateTime.Now);
            if (!memory.Save()) return 1;
            Console.WriteLine($"{loose.Count} loosened targets compressed again: {results.Sum(r => r.Changed)} files, {results.Sum(r => r.DiskBefore - r.DiskAfter)} bytes freed.");
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary>Writes a finished compression into the memory: its report file and one history line per target.</summary>
    static void Record(Memory memory, List<TargetResult> results, Algorithm method, Engine engine, TimeSpan elapsed, RunReport report, DateTime now)
    {
        foreach (TargetResult r in results)
        {
            if (!r.Failures.IsEmpty)
                report.Failed.Add((r.Path, r.Failures.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList()));
        }
        string run = memory.SaveReport(now, "compress", report);
        foreach (TargetResult r in results)
        {
            memory.History.Add(new HistoryEntry
            {
                When = now,
                Run = run,
                Action = "compress",
                Path = r.Path,
                Algorithm = method.ToString().ToUpperInvariant(),
                Before = r.DiskBefore,
                After = r.DiskAfter,
                LogicalBytes = r.Unavailable ? null : r.Logical,
                PackedFiles = r.PackedAfter(true),
                Scope = r.Scope ?? "",
                Files = r.Files,
                Changed = r.Changed,
                Skipped = r.Skipped,
                Failed = r.Failed,
                Seconds = Math.Round(elapsed.TotalSeconds / Math.Max(1, results.Count), 1),
                Cancelled = engine.Cancelled,
            });
        }
    }
}

/// <summary>
/// The weekly "--recompress" run, kept by the system's own scheduler: Task Scheduler on Windows (with the highest
/// rights when the window runs as administrator), a LaunchAgent on a Mac, the user's crontab on Linux.
/// Sunday 12:00; a computer that is off then simply waits for the next week.
/// </summary>
public static class Schedule
{
    const string TaskName = "RomRedux Recompress";
    const string Marker = "# RomRedux recompress";
    const string Label = "io.github.hero-999-dev.romredux.recompress";

    static string Exe => Environment.ProcessPath!;

    static string Agent => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", Label + ".plist");

    public static bool IsOn()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Run("schtasks", ["/Query", "/TN", TaskName], out _) == 0;
            if (OperatingSystem.IsMacOS()) return File.Exists(Agent);
            return Run("crontab", ["-l"], out string text) == 0 && text.Contains(Marker, StringComparison.Ordinal);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { return false; }
    }

    /// <summary>Turns the weekly run on or off; null when it worked, otherwise why not.</summary>
    public static string? Set(bool on, bool elevated)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (!on) return Run("schtasks", ["/Delete", "/TN", TaskName, "/F"], out string gone) == 0 ? null : gone.Trim();
                var args = new List<string> { "/Create", "/TN", TaskName, "/TR", $"\"{Exe}\" --recompress", "/SC", "WEEKLY", "/D", "SUN", "/ST", "12:00", "/F" };
                if (elevated) args.AddRange(["/RL", "HIGHEST"]);
                return Run("schtasks", args, out string made) == 0 ? null : made.Trim();
            }
            if (OperatingSystem.IsMacOS())
            {
                string uid = Run("id", ["-u"], out string id) == 0 ? id.Trim() : "501";
                Run("launchctl", ["bootout", $"gui/{uid}", Agent], out _);
                if (!on)
                {
                    File.Delete(Agent);
                    return null;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Agent)!);
                File.WriteAllText(Agent, $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                    <plist version="1.0">
                    <dict>
                      <key>Label</key><string>{Label}</string>
                      <key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(Exe)}</string><string>--recompress</string></array>
                      <key>StartCalendarInterval</key><dict><key>Weekday</key><integer>0</integer><key>Hour</key><integer>12</integer><key>Minute</key><integer>0</integer></dict>
                    </dict>
                    </plist>
                    """);
                return Run("launchctl", ["bootstrap", $"gui/{uid}", Agent], out string loaded) == 0 ? null : loaded.Trim();
            }
            Run("crontab", ["-l"], out string table);
            var lines = table.Split('\n').Where(l => l.Length > 0 && !l.Contains(Marker, StringComparison.Ordinal)
                && !l.StartsWith("no crontab", StringComparison.Ordinal)).ToList();
            if (on) lines.Add($"0 12 * * 0 '{Exe.Replace("'", "'\\''")}' --recompress {Marker}");
            return Run("crontab", ["-"], out string wrote, string.Join("\n", lines) + "\n") == 0 ? null : wrote.Trim();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    static int Run(string file, IEnumerable<string> args, out string output, string? input = null)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input != null, UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in args) info.ArgumentList.Add(a);
        using Process p = Process.Start(info)!;
        if (input != null)
        {
            p.StandardInput.Write(input);
            p.StandardInput.Close();
        }
        Task<string> error = p.StandardError.ReadToEndAsync();
        output = p.StandardOutput.ReadToEnd() + error.Result;
        p.WaitForExit(15000);
        return p.ExitCode;
    }
}
