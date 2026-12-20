#if UNIX_TESTS
using System.Diagnostics;
using RomRedux;

/// <summary>Exercise the real post-exchange decisions on two generated files, with no scheduler timing assumptions.</summary>
static class ExchangeChecks
{
    enum Case { Clean, OldEdit, NewEdit, BothEdited, OldReplaced, VisibleReplaced, VisibleMissing, OldLinked, VisibleLinked, OldMode }

    public static void Run(string directory)
    {
        if (OperatingSystem.IsWindows() || !Directory.Exists(directory)) throw new IOException("Use APFS or Btrfs.");
        var cases = Enum.GetValues<Case>();
        foreach (var scenario in cases)
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetFullPath(directory), $"exchange-{Guid.NewGuid():N}")).FullName;
            if (Platform.Refusal(root, new Engine()) is { } why) throw new IOException(why);
            Exercise(root, scenario);
            Directory.Delete(root, true);
        }
        Console.WriteLine($"All {cases.Length} exchange checks passed.");
    }

    static FileStat Stat(string path) => Native.Stat(path, out var s) ? s : throw new IOException(path);

    static void Exercise(string root, Case scenario)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string path = Path.Combine(root, "regular.bin"), temp = Path.Combine(root, ".romredux~swap.tmp");
        string other = Path.Combine(root, "third.bin");
        const string baseline = "sample-01";
        DateTime time = new(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        void Write(string file, string value)
        {
            File.WriteAllText(file, value);
            File.SetLastWriteTimeUtc(file, time);
        }
        void Check(bool success, string detail)
        {
            if (!success) throw new InvalidOperationException($"{scenario}: {detail}");
        }
        Write(path, baseline);
        Write(temp, baseline);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        FileStat source = Stat(path), copy = Stat(temp);
        using var watch = Native.Watcher.On(path, temp);
        Check(Native.Exchange(temp, path) == 0, "atomic exchange");
        switch (scenario)
        {
            case Case.OldEdit: Write(temp, "old-data!"); break;
            case Case.NewEdit: Write(path, "new-data!"); break;
            case Case.BothEdited:
                Write(temp, "old-data!");
                Write(path, "new-data!");
                break;
            case Case.OldReplaced:
                File.Move(temp, other);
                Write(temp, "unrelated");
                break;
            case Case.VisibleReplaced:
                File.Move(path, other);
                Write(path, "unrelated");
                break;
            case Case.VisibleMissing:
                File.Move(path, other);
                break;
            case Case.OldLinked:
            case Case.VisibleLinked:
                using (var link = Process.Start(new ProcessStartInfo("/bin/ln")
                {
                    UseShellExecute = false, ArgumentList = { scenario == Case.OldLinked ? temp : path, other }
                })!)
                    Check(link.WaitForExit(5000) && link.ExitCode == 0, "second name");
                break;
            case Case.OldMode:
                File.SetUnixFileMode(temp, UnixFileMode.UserRead);
                break;
        }

        // Reading either file through an ordinary descriptor would itself fire inotify.
        var retry = new BusyRetry();
        var result = Unix.FinishSwap(path, source, temp, copy, watch, ref retry, CancellationToken.None);
        switch (scenario)
        {
            case Case.Clean:
                Check(result == Unix.SwapEnd.Committed && !File.Exists(temp) && copy.SameFile(Stat(path)) &&
                    File.ReadAllText(path) == baseline, "only the verified replacement remains");
                break;
            case Case.OldEdit:
            case Case.OldMode:
                Check(result == Unix.SwapEnd.Restored && !File.Exists(temp) && source.SameFile(Stat(path)), "original returned");
                Check(File.ReadAllText(path) == (scenario == Case.OldEdit ? "old-data!" : baseline), "edit retained");
                if (scenario == Case.OldMode) Check(File.GetUnixFileMode(path) == UnixFileMode.UserRead, "mode retained");
                break;
            default:
                Check(result == Unix.SwapEnd.Conflict, "retained both files");
                string oldName = scenario == Case.OldReplaced ? other : temp;
                string newName = scenario is Case.VisibleReplaced or Case.VisibleMissing ? other : path;
                Check(source.SameFile(Stat(oldName)) && copy.SameFile(Stat(newName)), "original identities and names");
                Check(File.ReadAllText(oldName) == (scenario == Case.BothEdited ? "old-data!" : baseline), "original bytes");
                Check(File.ReadAllText(newName) == (scenario is Case.BothEdited or Case.NewEdit ? "new-data!" : baseline), "copy bytes");
                if (scenario is Case.VisibleReplaced or Case.OldReplaced)
                    Check(File.ReadAllText(scenario == Case.OldReplaced ? temp : path) == "unrelated", "unrelated file retained");
                if (scenario is Case.OldLinked or Case.VisibleLinked)
                    Check(File.ReadAllText(other) == baseline && Stat(other).Links == 2, "second name retained");
                if (scenario == Case.VisibleMissing) Check(!File.Exists(path), "no file inserted at the old name");
                break;
        }
        Console.WriteLine($"PASS exchange-{scenario} {result}");
    }
}
#endif
