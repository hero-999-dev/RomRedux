#if MAC_TESTS
using System.Diagnostics;
using System.Runtime.Versioning;
using RomRedux;

/// <summary>Acquire a real descriptor in the gap between the last reader check and RENAME_SWAP.</summary>
[SupportedOSPlatform("macos")]
static class MacSwapChecks
{
    enum Case { Release, Timeout, Cancel, LastDelay, WriteOld, WriteNew, WriteBoth, Permissions,
        ReplacedOld, ReplacedNew, BothHeld, BothHeldCancel }

    static FileStat Stat(string path) => Native.Stat(path, out var file) ? file : throw new IOException(path);

    public static void Run(string directory)
    {
        if (!OperatingSystem.IsMacOS() || !Directory.Exists(directory)) throw new IOException("Use a test folder on APFS.");
        var cases = Enum.GetValues<Case>();
        foreach (var scenario in cases)
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetFullPath(directory), $"late-reader-{Guid.NewGuid():N}")).FullName;
            if (Platform.Refusal(root, new Engine()) is { } why) throw new IOException(why);
            Exercise(root, scenario);
            Directory.Delete(root, true);
        }
        Console.WriteLine($"All {cases.Length} macOS late-reader checks passed.");
    }

    static void Exercise(string root, Case scenario)
    {
        string path = Path.Combine(root, "visible.bin"), temp = Path.Combine(root, ".romredux~sample.tmp");
        string moved = Path.Combine(root, "other.bin");
        DateTime time = new(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        string before = "base-----", old = before, copy = before;
        void Write(string file, string value)
        {
            File.WriteAllText(file, value);
            File.SetLastWriteTimeUtc(file, time);
        }
        void Check(bool success, string detail)
        {
            if (!success) throw new InvalidOperationException($"{scenario}: {detail}");
        }
        Write(path, before);
        Write(temp, before);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        FileStat original = Stat(path), replacement = Stat(temp);
        var retry = new BusyRetry();
        using var stop = new CancellationTokenSource();
        if (scenario == Case.LastDelay)
            for (int i = 0; i < 3; i++) Check(retry.Wait(stop.Token), "preflight retry");

        using var watch = Native.Watcher.On(path, temp);
        Check(SpinWait.SpinUntil(() => !Native.HeldOpen(path) && !Native.HeldOpen(temp), 5000), "preflight is clear");
        bool both = scenario is Case.BothHeld or Case.BothHeldCancel;
        string second = both ? "exec 4<\"$2\" || exit 1; " : "";
        using var holder = Process.Start(new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            ArgumentList = { "-c", "exec 3<\"$1\" || exit 1; " + second + "echo ready; read -r line", "reader", path, temp },
        })!;
        void Release()
        {
            holder.StandardInput.WriteLine("done");
            Check(holder.WaitForExit(5000) && holder.ExitCode == 0, "reader closed");
        }

        try
        {
            Check(holder.StandardOutput.ReadLine() == "ready", "reader acquired the original");
            Check(Native.Exchange(temp, path) == 0, "atomic exchange");
            Check(original.SameFile(Stat(temp)) && replacement.SameFile(Stat(path)), "both identities");
            using var started = new ManualResetEventSlim();
            var timer = Stopwatch.StartNew();
            var job = Task.Run(() =>
            {
                started.Set();
                return Unix.FinishSwap(path, original, temp, replacement, watch, ref retry, stop.Token);
            });
            Check(started.Wait(5000), "worker started");
            Thread.Sleep(180);
            Check(!job.IsCompleted && !holder.HasExited && File.Exists(temp) && File.Exists(path), "both files retained during wait");
            switch (scenario)
            {
                case Case.Release:
                case Case.LastDelay:
                    Release();
                    break;
                case Case.Cancel:
                case Case.BothHeldCancel:
                    stop.Cancel();
                    break;
                case Case.WriteOld: Write(temp, old = "old-edit!"); break;
                case Case.WriteNew: Write(path, copy = "new-edit!"); break;
                case Case.WriteBoth:
                    Write(temp, old = "old-edit!");
                    Write(path, copy = "new-edit!");
                    break;
                case Case.Permissions: File.SetUnixFileMode(temp, UnixFileMode.UserRead); break;
                case Case.ReplacedOld:
                    File.Move(temp, moved);
                    Write(temp, old = "unrelated");
                    break;
                case Case.ReplacedNew:
                    File.Move(path, moved);
                    Write(path, copy = "unrelated");
                    break;
            }
            Check(job.Wait(10000), "bounded completion");
            var expected = scenario switch
            {
                Case.Release or Case.LastDelay => Unix.SwapEnd.Committed,
                Case.Timeout or Case.Cancel or Case.WriteOld or Case.Permissions => Unix.SwapEnd.Restored,
                _ => Unix.SwapEnd.Conflict,
            };
            Check(job.Result == expected, $"expected {expected}, got {job.Result}");
            if (scenario is Case.Timeout or Case.BothHeld)
                Check(timer.ElapsedMilliseconds >= 1450 && !holder.HasExited, "bounded retry elapsed");
            if (scenario == Case.LastDelay)
                Check(timer.ElapsedMilliseconds >= 780 && !retry.Wait(stop.Token), "same four waits across the exchange");
            if (scenario is Case.Cancel or Case.BothHeldCancel)
                Check(timer.ElapsedMilliseconds < 1450, "cancellation ended the wait");
            if (expected == Unix.SwapEnd.Conflict)
            {
                Check(File.ReadAllText(temp) == old && File.ReadAllText(path) == copy, "both edits retained");
                if (scenario is Case.ReplacedOld or Case.ReplacedNew)
                    Check(File.ReadAllText(moved) == before, "renamed file retained");
            }
            else
            {
                bool restored = expected == Unix.SwapEnd.Restored;
                Check((restored ? original : replacement).SameFile(Stat(path)) && !File.Exists(temp), "only the right file remains");
                Check(File.ReadAllText(path) == (restored ? old : copy), "exact bytes");
            }
            if (scenario == Case.Permissions) Check(File.GetUnixFileMode(path) == UnixFileMode.UserRead, "mode preserved");
            Console.WriteLine($"PASS late-{scenario} {timer.ElapsedMilliseconds}ms {expected}");
        }
        finally
        {
            stop.Cancel();
            if (!holder.HasExited) Release();
        }
    }
}
#endif
