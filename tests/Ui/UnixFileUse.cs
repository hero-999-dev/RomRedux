using System.Diagnostics;
using System.Runtime.Versioning;
using RomRedux;

/// <summary>Exercise the packaged engine on disposable files while a separate process has the original open.</summary>
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("linux")]
static class UnixFileUse
{
    enum Scenario { Release, Timeout, Cancel, Write, Replace, Permissions, CopyWrite, CopyReplace, SourceMoved,
        LastRetry, SameProcess, HardLink, Shared, Exclusive, ExclusiveTimeout, ExclusiveCancel, NewReader }

    static bool Emulated => Environment.GetEnvironmentVariable("RR_EMULATED_TESTS") == "1";

    public static void Run(string parent)
    {
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
        // Verify the exact retry count and the delay budget separately from any filesystem latency.
        var budget = new BusyRetry();
        var timer = Stopwatch.StartNew();
        int retries = 0;
        while (budget.Wait(CancellationToken.None))
            if (++retries > 4) throw new InvalidOperationException("Excess retry");
        if (retries != 4 || timer.ElapsedMilliseconds < 1450)
            throw new InvalidOperationException("Short retry budget");
        Console.WriteLine($"PASS bounded retry {retries} waits in {timer.ElapsedMilliseconds}ms");
        string root = Path.Combine(Path.GetFullPath(parent), $"rr-reader-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        if (Platform.Refusal(root, new Engine()) is { } why) throw new IOException(why);
        int count = 0;
        foreach (bool restore in new[] { false, true })
        {
            foreach (var scenario in Enum.GetValues<Scenario>())
            {
                if (OperatingSystem.IsMacOS() && scenario > Scenario.SourceMoved) continue;
                if (OperatingSystem.IsLinux() && !restore &&
                    scenario is Scenario.CopyWrite or Scenario.CopyReplace or Scenario.SourceMoved) continue;
                Exercise(root, restore, scenario);
                count++;
            }
        }
        Directory.Delete(root);
#if UNIX_TESTS
        if (Platform.Recover().Count != 0) throw new InvalidOperationException("Unexpected file-use recovery entries.");
#endif
        Console.WriteLine($"All {count} {Platform.System} file-use scenarios passed.");
    }

    static void Exercise(string root, bool restore, Scenario scenario)
    {
        string action = restore ? "decompress" : "compress";
        string name = $"{action}-{scenario}";
        string path = Path.Combine(root, $"{name}.txt");
        var method = Platform.Algorithms[0].Value;
        byte[] expected = new byte[256 * 1024];
        for (int i = 0; i < expected.Length; i++) expected[i] = (byte)(65 + i % 23);
        File.WriteAllBytes(path, expected);
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(path, mode);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
        DateTime time = File.GetLastWriteTimeUtc(path);
        if (restore)
        {
            var setup = new Engine().Compress([path], method, CancellationToken.None).Single();
            Check(setup.Changed == 1, "prepare compressed file");
        }
        Check(Native.Probe(path, expected.Length).Compressed == restore, "initial compression state");

        // The path is a positional parameter. The reader keeps fd 3 open until we send a line on stdin.
        bool exclusive = scenario is Scenario.Exclusive or Scenario.ExclusiveTimeout or Scenario.ExclusiveCancel;
        bool cancel = scenario is Scenario.Cancel or Scenario.ExclusiveCancel;
        bool timeout = scenario is Scenario.Timeout or Scenario.ExclusiveTimeout;
        string flock = exclusive ? "flock -xn 3 || exit 1; " : "";
        using var otherReader = scenario == Scenario.SameProcess ? File.OpenRead(path) : null;
        using var holder = Process.Start(new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            ArgumentList = { "-c", "exec 3<\"$1\" || exit 1; " + flock + "echo ready; read -r line", "reader", path },
        })!;
        Check(holder.StandardOutput.ReadLine() == "ready", "start reader");
        var engine = new Engine();
        using var stop = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var job = Task.Run(() => (restore ? engine.Decompress([path], stop.Token)
            : engine.Compress([path], method, stop.Token)).Single());
        try
        {
            // SetTimes precedes byte verification. The copy may still be under verification
            // when its timestamp matches, especially with a software-emulated CPU.
            string? copy = null;
            bool needsCopy = (OperatingSystem.IsMacOS() || restore) && !exclusive;
            while (needsCopy && !job.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(10))
            {
                copy = Directory.EnumerateFiles(root, ".romredux~*.tmp").FirstOrDefault(f => File.GetLastWriteTimeUtc(f) == time);
                if (copy != null) break;
                Thread.Sleep(5);
            }
            if (needsCopy && copy == null) throw new InvalidOperationException($"{name}: no prepared copy");
            Check(SpinWait.SpinUntil(() => engine.Working || job.IsCompleted, 5000), "worker started");
#if UNIX_TESTS && !MAC_TESTS
            // These cases specifically test a change *during* the reader wait. Before the
            // watch exists, a rename can legitimately fail verification with ENOENT.
            if (needsCopy && OperatingSystem.IsLinux() && scenario is not
                (Scenario.Release or Scenario.Timeout or Scenario.Cancel or Scenario.LastRetry or Scenario.SameProcess))
                Check(SpinWait.SpinUntil(() => job.IsCompleted || WatchingBoth(path, copy!), 10000) &&
                    !job.IsCompleted, "both inotify watches installed before changing a file");
#endif
            // A /proc scan under CPU emulation can consume the margin between 700 and
            // 950 ms. Hold the reader longer in that case, still inside the 1500 ms budget.
            int lateRelease = Emulated ? 1250 : 950;
            Thread.Sleep(scenario == Scenario.LastRetry ? lateRelease : 200);
            if (scenario == Scenario.LastRetry)
                Console.WriteLine($"HOLD {name} minimum={lateRelease}ms elapsed={clock.ElapsedMilliseconds}ms");
            Check(!job.IsCompleted && !holder.HasExited, "still waiting for the reader");
            switch (scenario)
            {
                case Scenario.Cancel:
                case Scenario.ExclusiveCancel:
                    stop.Cancel();
                    break;
                case Scenario.Write:
                    expected[0] ^= 1;
                    File.WriteAllBytes(path, expected);
                    File.SetLastWriteTimeUtc(path, time);
                    break;
                case Scenario.Replace:
                    expected[0] ^= 1;
                    string replacement = path + ".replacement";
                    File.WriteAllBytes(replacement, expected);
                    File.SetLastWriteTimeUtc(replacement, time);
                    File.SetUnixFileMode(replacement, mode);
                    File.Move(replacement, path, overwrite: true);
                    break;
                case Scenario.Permissions:
                    mode &= ~UnixFileMode.GroupRead;
                    File.SetUnixFileMode(path, mode);
                    break;
                case Scenario.CopyWrite:
                    File.WriteAllText(copy!, "modified during wait");
                    break;
                case Scenario.CopyReplace:
                    File.WriteAllText(path + ".unrelated", "another file");
                    File.Move(path + ".unrelated", copy!, overwrite: true);
                    break;
                case Scenario.SourceMoved:
                    File.Move(path, copy!, overwrite: true);
                    break;
                case Scenario.HardLink:
                case Scenario.Shared:
                    var command = scenario == Scenario.Shared ? new ProcessStartInfo("cp") : new ProcessStartInfo("ln");
                    if (scenario == Scenario.Shared) command.ArgumentList.Add("--reflink=always");
                    command.ArgumentList.Add(path);
                    command.ArgumentList.Add(path + ".linked");
                    using (var link = Process.Start(command)!)
                        Check(link.WaitForExit(5000) && link.ExitCode == 0, "create a second link or shared extent");
                    break;
                case Scenario.NewReader:
                    File.OpenRead(path).Dispose();
                    break;
            }
            if (!timeout && !cancel) Release();
            TargetResult result = job.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            clock.Stop();
            bool changed = scenario is Scenario.Release or Scenario.LastRetry or Scenario.Exclusive;
            if (changed)
                Check(result.Changed == 1 && result.Failed == 0 && !engine.Cancelled, "one successful change");
            else if (cancel)
                Check(engine.Cancelled && result.Changed == 0 && result.Failed == 0, "cancel without reporting failure");
            else
                Check(result.Changed == 0 && result.Failed == 1 && result.Failures.Single().Reason == "kullanımda",
                    $"decline unsafe swap (changed={result.Changed}, failed={result.Failed}, reason={result.Failures.FirstOrDefault()?.Reason})");
            if (timeout)
                Check(clock.ElapsedMilliseconds >= 1450 && !holder.HasExited, "bounded retry with reader still open");
            if (scenario is Scenario.LastRetry or Scenario.SameProcess)
                Check(clock.ElapsedMilliseconds >= 1450, $"last retry reached ({clock.ElapsedMilliseconds}ms)");
            Check(engine.DoneFiles == (cancel ? 0 : 1), "count only the final outcome");
            if (exclusive && !holder.HasExited) Release();
            if (scenario == Scenario.CopyReplace)
            {
                Check(File.ReadAllText(copy!) == "another file", "unrelated replacement survived cleanup");
                File.Delete(copy!);
            }
            if (scenario == Scenario.SourceMoved)
            {
                Check(!File.Exists(path) && File.Exists(copy), "moved original survived cleanup");
                File.Move(copy!, path);
            }
            Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(expected), "contents preserved");
            Check(File.GetLastWriteTimeUtc(path) == time && File.GetUnixFileMode(path) == mode, "time and permissions preserved");
            if (scenario is Scenario.HardLink or Scenario.Shared)
            {
                Check(File.ReadAllBytes(path + ".linked").AsSpan().SequenceEqual(expected), "linked content preserved");
                Check(Native.Probe(path, expected.Length).Blocked, "linked file cannot be processed");
                File.Delete(path + ".linked");
            }
            // Probe deliberately avoids inspecting extents when more than one name references the inode.
            // Check the actual compression flag after removing only the test's second name.
            if (scenario is not (Scenario.Write or Scenario.Replace))
                Check(Native.Probe(path, expected.Length).Compressed == (changed ? !restore : restore),
                    "final compression state");
            Check(!Directory.EnumerateFiles(root, ".romredux~*.tmp").Any(), "temporary copy removed");
            Console.WriteLine($"PASS {name} {clock.ElapsedMilliseconds}ms changed={result.Changed} failed={result.Failed} cancelled={engine.Cancelled}");
        }
        finally
        {
            stop.Cancel();
            if (!holder.HasExited) Release();
        }
        File.Delete(path);

        void Release()
        {
            holder.StandardInput.WriteLine("done");
            Check(holder.WaitForExit(5000) && holder.ExitCode == 0, "release reader");
        }

        void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException($"{name}: {detail}");
        }
    }

#if UNIX_TESTS && !MAC_TESTS
    // Read only this test process's kernel watch descriptors. Opening the files
    // being watched would itself change the outcome of the new-reader test.
    static bool WatchingBoth(string path, string copy)
    {
        if (!Native.Stat(path, out var original) || !Native.Stat(copy, out var prepared)) return false;
        string first = $" ino:{original.Inode:x} ", second = $" ino:{prepared.Inode:x} ";
        foreach (string fd in Directory.EnumerateFiles("/proc/self/fdinfo"))
        {
            try
            {
                string text = File.ReadAllText(fd);
                if (text.Contains("inotify wd:") && text.Contains(first) && text.Contains(second)) return true;
            }
            catch (IOException) { } // A descriptor may close while it is being enumerated.
        }
        return false;
    }
#endif
}
