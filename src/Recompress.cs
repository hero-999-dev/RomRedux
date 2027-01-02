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

    internal static string Hint => L.T("Geri açtığın ya da yerine başkası gelen klasörler atlanır. Yeniden dahil etmek için Sıkıştır sekmesinden elle sıkıştır.");

    internal static List<RepeatApproval> Prepare(Memory memory, Engine engine, CancellationToken ct, Algorithm? method = null,
        IReadOnlyCollection<string>? only = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!memory.CheckCurrentProfile()) throw new InvalidOperationException(IdleOffer.Changed);
        var bound = RepeatTarget.Eligible(memory, engine);
        if (only != null)
            foreach (string path in bound.Keys.Except(only, StringComparer.FromComparison(Native.PathComparison)).ToArray()) bound.Remove(path);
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
        // The copy without a window only looks, and stops looking as soon as it sees this one.
        bool background = Background.Running(memory.ProfileFile);
        if (Process.GetProcessesByName(self).Length > (background ? 2 : 1))
        {
            Console.WriteLine("RomRedux is open; the window keeps the memory, nothing was done.");
            return 0;
        }
        var taken = memory.BeginOperation();
        for (int wait = 0; background && taken == null && wait < 20; wait++)
        {
            Thread.Sleep(500);
            memory = Memory.Load(memory.ProfileFile);
            taken = memory.BeginOperation();
        }
        using var lease = taken;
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
        var kept = results.Where(r => !r.Missed(compress: true)).ToList();
        if (kept.Count == 0) return;
        string run = memory.SaveReport(now, "compress", report);
        foreach (TargetResult r in kept)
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
/// The weekly or daily "--recompress" run, kept by the system's own scheduler: Task Scheduler on Windows (with the highest
/// rights when the window runs as administrator), a LaunchAgent on a Mac, the user's crontab on Linux.
/// 12:00, on Sundays or every day; a computer that is off then simply waits for the next time.
/// </summary>
public static class Schedule
{
    public enum Repeat { Off, Weekly, Daily }

    /// <summary>What the windows offer, in the order of <see cref="Repeat"/>.</summary>
    public static string[] Choices =>
        [L.T("Kendiliğinden tekrar kapalı"), L.T("Haftada bir kendiliğinden"), L.T("Her gün kendiliğinden")];

    const string TaskName = "RomRedux Recompress";
    const string Marker = "# RomRedux recompress";
    const string Label = "io.github.hero-999-dev.romredux.recompress";

    static string Exe => Environment.ProcessPath!;

    static string Agent => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", Label + ".plist");

    public static Repeat Current()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return Run("schtasks", ["/Query", "/TN", TaskName, "/XML"], out string task) == 0 ? InTask(task) : Repeat.Off;
            if (OperatingSystem.IsMacOS()) return File.Exists(Agent) ? InPlist(File.ReadAllText(Agent)) : Repeat.Off;
            return ReadTable(Cron(null)) is { } table ? InCron(table, Exe) : Repeat.Off;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or
            UnauthorizedAccessException or DecoderFallbackException) { return Repeat.Off; }
    }

    internal static Repeat InTask(string xml) =>
        xml.Contains("<ScheduleByDay>", StringComparison.Ordinal) ? Repeat.Daily : Repeat.Weekly;

    internal static Repeat InPlist(string plist) =>
        plist.Contains("<key>Weekday</key>", StringComparison.Ordinal) ? Repeat.Weekly : Repeat.Daily;

    internal static Repeat InCron(string table, string exe)
    {
        var lines = table.Split('\n').Select(s => s.TrimEnd('\r')).ToHashSet();
        foreach (var repeat in new[] { Repeat.Daily, Repeat.Weekly })
            if (CronLine(exe, repeat) is { } line && lines.Contains(line)) return repeat;
        return Repeat.Off;
    }

    internal static string[] TaskArguments(Repeat repeat, string exe, bool elevated) =>
    [
        "/Create", "/TN", TaskName, "/TR", $"\"{exe}\" --recompress",
        .. repeat == Repeat.Daily ? new[] { "/SC", "DAILY" } : ["/SC", "WEEKLY", "/D", "SUN"],
        "/ST", "12:00", "/F", .. elevated ? new[] { "/RL", "HIGHEST" } : [],
    ];

    internal static string Plist(Repeat repeat, string exe) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>{Label}</string>
          <key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(exe)}</string><string>--recompress</string></array>
          <key>StartCalendarInterval</key><dict>{(repeat == Repeat.Daily ? "" : "<key>Weekday</key><integer>0</integer>")}<key>Hour</key><integer>12</integer><key>Minute</key><integer>0</integer></dict>
        </dict>
        </plist>
        """;

    /// <summary>Chooses how often the run repeats, replacing the earlier choice; null when it worked, otherwise why not.</summary>
    public static string? Set(Repeat repeat, bool elevated)
    {
        bool on = repeat != Repeat.Off;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (!on) return Run("schtasks", ["/Delete", "/TN", TaskName, "/F"], out string gone) == 0 ? null : gone.Trim();
                return Run("schtasks", TaskArguments(repeat, Exe, elevated), out string made) == 0 ? null : made.Trim();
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
                File.WriteAllText(Agent, Plist(repeat, Exe));
                // The removal above ends in the background; changing between weekly and daily may have to wait for it.
                for (int attempt = 0; ; attempt++)
                {
                    if (Run("launchctl", ["bootstrap", $"gui/{uid}", Agent], out string loaded) == 0) return null;
                    if (attempt == 5) return loaded.Trim();
                    Thread.Sleep(300);
                }
            }
            return SetCron(repeat, Exe, Cron);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException
            or DecoderFallbackException or EncoderFallbackException)
        {
            return e.Message;
        }
    }

    /// <summary>Ends the repeat if it runs this very program; another copy's stays. Null when nothing of it is left.</summary>
    internal static string? Forget()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (TaskProgram() is not { } program || !program.Trim('"').Equals(Exe, StringComparison.OrdinalIgnoreCase)) return null;
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (!File.Exists(Agent) || !File.ReadAllText(Agent).Contains($"<string>{System.Security.SecurityElement.Escape(Exe)}</string>", StringComparison.Ordinal)) return null;
            }
            else if (Current() == Repeat.Off) return null;
            return Set(Repeat.Off, elevated: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { return e.Message; }
    }

    // The scheduler's own interface: what schtasks prints loses letters outside the console's code page.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static string? TaskProgram()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        try { return service.GetFolder("\\").GetTask(TaskName).Definition.Actions.Item(1).Path; }
        catch (IOException) { return null; } // no such task
    }

    /// <summary>
    /// Lets the task that starts the first program start the second one, with its days, hour and rights as they are.
    /// The same program twice only asks whether Windows allows it. Null when it worked or there is no such task.
    /// </summary>
    internal static string? Move(string from, string to)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            if (TaskProgram() is not { } program || !program.Trim('"').Equals(from, StringComparison.OrdinalIgnoreCase)) return null;
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
            service.Connect();
            dynamic folder = service.GetFolder("\\");
            dynamic task = folder.GetTask(TaskName).Definition;
            task.Actions.Item(1).Path = program.StartsWith('"') ? $"\"{to}\"" : to;
            folder.RegisterTaskDefinition(TaskName, task, 4, null, null, (int)task.Principal.LogonType, null); // 4: only change it
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { return e.Message; }
    }

    internal readonly record struct CronResult(int Code, string Output, string Error);
    static string? CronLine(string exe, Repeat repeat) =>
        !exe.StartsWith('/') || exe.Contains('%') || exe.Any(char.IsControl) ? null :
            $"0 12 * * {(repeat == Repeat.Daily ? "*" : "0")} '{exe.Replace("'", "'\\''")}' --recompress {Marker}";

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
    internal static string? SetCron(Repeat repeat, string exe, Func<string?, CronResult> execute)
    {
        if (CronLine(exe, Repeat.Weekly) is not { } weekly || CronLine(exe, Repeat.Daily) is not { } daily)
            return "crontab: invalid executable path";
        bool on = repeat != Repeat.Off;
        string line = repeat == Repeat.Daily ? daily : weekly, other = repeat == Repeat.Daily ? weekly : daily;
        var first = execute(null);
        if (ReadTable(first) is not { } table)
            return first.Error.Length == 0 ? "crontab -l: incomplete result" : first.Error.Trim();
        var output = new StringBuilder();
        bool kept = false;
        for (int at = 0; at < table.Length;)
        {
            int end = table.IndexOf('\n', at);
            var row = table.AsSpan(at, end - at).TrimEnd('\r');
            bool own = row.SequenceEqual(line);
            if ((!own && !row.SequenceEqual(other)) || (own && on && !kept)) output.Append(table, at, end - at + 1);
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
