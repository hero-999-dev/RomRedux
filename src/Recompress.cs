using System.Diagnostics;
using System.Text;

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
        // Read-only diagnostics also support old records with no identity.
        return SelectionPreview.Roots(list);
    }

    /// <summary>The measured targets that hold plain files worth compressing.</summary>
    public static List<TargetResult> Loose(IEnumerable<TargetResult> measured) => measured.Where(r => r.LooseFiles > 0).ToList();

    internal static string Hint => L.T("Kimliği doğrulanamayan veya sonradan geri açılan hedefler atlanır. Yeniden dahil etmek için Sıkıştır sekmesinden elle sıkıştır.");

    internal static List<RepeatApproval> Prepare(Memory memory, Engine engine, CancellationToken ct, Algorithm? method = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!memory.CheckCurrentProfile()) throw new InvalidOperationException(IdleOffer.Changed);
        var bound = RepeatTarget.Eligible(memory, engine);
        if (bound.Count == 0) return [];
        var result = new List<RepeatApproval>();
        foreach (var r in engine.ReviewRepeat(memory, bound, ct, method))
        {
            ct.ThrowIfCancellationRequested();
            if (r.Unavailable || r.LooseFiles <= 0 || r.ReviewStamp == null || r.Scope == null) continue;
            var target = bound[r.Path];
            if (r.TargetKey == target.Identity && target.Current(engine))
                result.Add(new(target, r.ReviewStamp, r.Scope, r.LooseFiles, r.Loose, method));
        }
        return result;
    }

    /// <summary>
    /// Measures the candidates and compresses the loose ones with <paramref name="method"/>, then writes the run into the
    /// memory as the window would. Does nothing while a RomRedux window is open, so two copies never write one memory file.
    /// Returns 0 when it ran or had nothing to do, 1 when it could not, 2 when it ran but left files undone
    /// (the scheduler then shows the run as not clean; the report names each file).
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
        try
        {
            var engine = memory.CreateEngine();
            var loose = Prepare(memory, engine, CancellationToken.None, method);
            if (loose.Count == 0)
            {
                Console.WriteLine("No verified target with eligible files.");
                return 0;
            }
            var watch = Stopwatch.StartNew();
            List<TargetResult> results = engine.CompressRepeated(memory, loose, method, CancellationToken.None);
            watch.Stop();
            memory.ForgetReadings();
            Record(memory, results, method, engine, watch.Elapsed, new RunReport { Elevated = elevated }, DateTime.Now);
            if (!memory.Save()) return 1;
            Console.WriteLine($"{loose.Count} loosened targets compressed again: {results.Sum(r => r.Changed)} files, {results.Sum(r => r.DiskBefore - r.DiskAfter)} bytes freed.");
            int undone = results.Sum(r => r.Failed);
            if (undone == 0) return 0;
            Console.Error.WriteLine($"{undone} files could not be compressed ({results.Sum(r => r.Busy)} in use or just changed). See the run report.");
            return 2;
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
                TargetKey = r.TargetKey,
                Repeated = true,
                Files = r.Files,
                Changed = r.Changed,
                Skipped = r.Skipped,
                Failed = r.Failed,
                Busy = r.Busy,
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
            return CronLine(Exe) is { } line && ReadTable(Cron(null)) is { } table &&
                table.Split('\n').Any(s => s.TrimEnd('\r') == line);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or
            UnauthorizedAccessException or DecoderFallbackException) { return false; }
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
            return SetCron(on, Exe, Cron);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException
            or DecoderFallbackException or EncoderFallbackException)
        {
            return e.Message;
        }
    }

    internal readonly record struct CronResult(int Code, string Output, string Error);
    static string? CronLine(string exe) =>
        !exe.StartsWith('/') || exe.Contains('%') || exe.Any(char.IsControl) ? null :
            $"0 12 * * 0 '{exe.Replace("'", "'\\''")}' --recompress {Marker}";

    // Unknown diagnostics, partial reads, warnings and malformed input are
    // never a blank table. Only the C locale's exact "no table" reply qualifies.
    static string? ReadTable(CronResult read)
    {
        if (read.Code == 1 && read.Output.Length == 0 &&
            read.Error.TrimEnd('\n', '\r') == "no crontab for " + Environment.UserName) return "";
        if (read.Code != 0 || read.Error.Length != 0 || read.Output.Contains('\0') ||
            (read.Output.Length > 0 && !read.Output.EndsWith('\n'))) return null;
        return read.Output;
    }

    // A null input lists the table. Preserve every unrelated byte, including
    // blank lines, comments and other installations with the same marker.
    internal static string? SetCron(bool on, string exe, Func<string?, CronResult> execute)
    {
        if (CronLine(exe) is not { } line) return "crontab: invalid executable path";
        var first = execute(null);
        if (ReadTable(first) is not { } table)
            return first.Error.Length == 0 ? "crontab -l: incomplete result" : first.Error.Trim();
        var output = new StringBuilder();
        bool kept = false;
        for (int at = 0; at < table.Length;)
        {
            int end = table.IndexOf('\n', at);
            bool own = table.AsSpan(at, end - at).TrimEnd('\r').SequenceEqual(line);
            if (!own || (on && !kept)) output.Append(table, at, end - at + 1);
            kept |= own;
            at = end + 1;
        }
        if (on && !kept) output.Append(line).Append('\n');
        string wanted = output.ToString();
        if (wanted == table) return null;
        // crontab has no compare-and-swap. Never retry by overwriting a change.
        if (execute(null) != first) return "crontab -l: table changed";
        var put = execute(wanted);
        if (put.Code != 0 || put.Error.Length != 0)
            return put.Error.Length == 0 ? "crontab: write failed" : put.Error.Trim();
        return ReadTable(execute(null)) == wanted ? null : "crontab -l: verification failed";
    }

    static CronResult Cron(string? input) => RunCron("crontab", input);

    internal static CronResult RunCron(string executable, string? input)
    {
        var utf8 = new UTF8Encoding(false, true);
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = input != null
        };
        info.ArgumentList.Add(input == null ? "-l" : "-");
        info.Environment["LC_ALL"] = info.Environment["LANG"] = "C";
        info.Environment.Remove("LANGUAGE");
        byte[]? data = input == null ? null : utf8.GetBytes(input);
        if (data != null) info.StandardInputEncoding = utf8;
        using var p = Process.Start(info)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        try
        {
            // Read bytes directly so that a BOM is never silently discarded
            // and an invalid encoding cannot round-trip as replacement text.
            using var output = new MemoryStream();
            using var errors = new MemoryStream();
            var stdout = p.StandardOutput.BaseStream.CopyToAsync(output, token);
            var stderr = p.StandardError.BaseStream.CopyToAsync(errors, token);
            if (data != null)
            {
                p.StandardInput.BaseStream.WriteAsync(data.AsMemory(), token).AsTask().GetAwaiter().GetResult();
                p.StandardInput.Close();
            }
            Task.WhenAll(stdout, stderr, p.WaitForExitAsync(token)).GetAwaiter().GetResult();
            return new(p.ExitCode, utf8.GetString(output.ToArray()), utf8.GetString(errors.ToArray()));
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(); } catch (InvalidOperationException) { }
            throw new IOException("crontab: timeout");
        }
    }

    static int Run(string file, IEnumerable<string> args, out string output)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in args) info.ArgumentList.Add(a);
        using Process p = Process.Start(info)!;
        Task<string> error = p.StandardError.ReadToEndAsync();
        output = p.StandardOutput.ReadToEnd() + error.Result;
        p.WaitForExit(15000);
        return p.ExitCode;
    }
}
