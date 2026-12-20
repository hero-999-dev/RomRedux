#if UNIX_TESTS
using System.Diagnostics;
using RomRedux;

static class RecoveryChecks
{
    static readonly string[] Cases =
    [
        "unfinished", "intent", "replaced", "moved", "swapped", "newer", "target-changed", "temp-changed",
        "reader", "legacy", "equal-time", "both-old-later", "both-new-later", "only-current", "legacy-conflict",
        "tab-and-newline", "permissions", "changed-same-size"
    ];

    static string DirectoryOf(string name) => Path.Combine(Unix.Journal.TestFolder!, name);
    static string Original(string name) => Path.Combine(DirectoryOf(name), name == "tab-and-newline" ? "a\tb\nc.txt" : "original.bin");
    static string? Temp(string name) => Directory.EnumerateFiles(DirectoryOf(name), ".romredux~*.tmp").SingleOrDefault();
    static FileStat Stat(string path) => Native.Stat(path, out var s) ? s : throw new IOException(path);
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    public static void Run(string phase, string target)
    {
        Unix.Journal.TestFolder = Path.Combine(target, "recovery-v2");
        if (phase == "busy")
        {
            bool refused = false;
            try { using var other = Unix.Journal.Enter(); }
            catch (IOException) { refused = true; }
            Check(refused, "another process must not recover active writes");
            return;
        }
        if (phase == "write")
        {
            if (Directory.Exists(Unix.Journal.TestFolder)) throw new IOException("Use an empty test folder.");
            using var lease = Unix.Journal.Enter();
            foreach (string name in Cases) Write(name);
            Check(Unix.Journal.Recover().Count == 0 && Temp("unfinished") != null, "active lease ignored");
            using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, ArgumentList = { "--recovery", "busy", target },
            })!;
            Check(other.WaitForExit(15000) && other.ExitCode == 0, "journal lock across processes");
            Console.WriteLine($"Prepared {Cases.Length} pending journal entries.");
            return;
        }
        if (phase != "read") throw new ArgumentException(phase);

        using var holder = Process.Start(new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            ArgumentList = { "-c", "exec 3<\"$1\" || exit 1; echo ready; read -r line", "reader", Temp("reader")! },
        })!;
        Check(holder.StandardOutput.ReadLine() == "ready", "reader");
        try
        {
            var report = Unix.Journal.Recover(new Engine([DirectoryOf("newer")]));
            Check(Temp("newer") != null && File.ReadAllText(Original("newer")) == "base",
                "recovery respects newly protected directories");
            foreach (string s in report) Console.WriteLine(s);
            Check(report.Any(s => s.Contains("İkisi de korundu", StringComparison.Ordinal)), "visible conflict message");
            Check(Temp("reader") != null, "held copy not removed");
        }
        finally
        {
            holder.StandardInput.WriteLine("end");
            Check(holder.WaitForExit(5000), "release reader");
        }
        Unix.Journal.Recover();
        foreach (string name in Cases)
        {
            Read(name);
            Console.WriteLine($"PASS recovery-{name}");
        }
        int count = File.ReadAllLines(Unix.Journal.Log).Length;
        Check(count > 0 && count < Cases.Length, "only unresolved entries retained");
        Unix.Journal.Recover();
        Check(File.ReadAllLines(Unix.Journal.Log).Length == count, "idempotent recovery");
        foreach (string name in Cases) Read(name);
        Console.WriteLine($"All {Cases.Length} recovery cases passed.");
    }

    static void Write(string name)
    {
        Directory.CreateDirectory(DirectoryOf(name));
        string path = Original(name);
        File.WriteAllText(path, "base");
        var source = Stat(path);
        if (name.StartsWith("legacy", StringComparison.Ordinal))
        {
            string legacy = Path.Combine(DirectoryOf(name), ".romredux~legacy.tmp");
            File.WriteAllText(legacy, "unverified");
            if (name == "legacy") File.AppendAllText(Unix.Journal.Log, $"{legacy}\t{path}\n");
            else File.AppendAllText(Unix.Journal.Log,
                $"{legacy}\t{path}\t{source.Identity}\t{Stat(legacy).Identity}\nswap\t{legacy}\t{path}\n");
            return;
        }

        string temp = Unix.NewTemp(path, source, out _);
        if (name == "unfinished") { File.WriteAllText(temp, "partial"); return; }
        if (name == "moved") { File.Move(path, temp, true); return; }
        if (name == "replaced") { Replace(temp); return; }
        File.WriteAllText(temp, "base");
        Check(Unix.SameContent(path, temp, out string digest), "verified baseline");
        Unix.Journal.Swapping(temp, path, Stat(temp), source, digest);
        if (name == "intent") return;
        if (name == "equal-time")
        {
            // Hold one descriptor across the exchange. A different process opens the same name afterwards.
            // Their writes land on different inodes and must both survive an independent recovery launch.
            using var first = Writer(path, "edit A");
            Unix.Check(Native.Exchange(temp, path), "test exchange");
            using var second = Writer(path, "edit B");
            first.StandardInput.WriteLine("write");
            second.StandardInput.WriteLine("write");
            Check(first.WaitForExit(5000) && first.ExitCode == 0 &&
                  second.WaitForExit(5000) && second.ExitCode == 0, "two writers completed");
            var same = DateTime.UtcNow.AddDays(-1);
            File.SetLastWriteTimeUtc(temp, same);
            File.SetLastWriteTimeUtc(path, same);
            Check(File.ReadAllText(temp) == "edit A" && File.ReadAllText(path) == "edit B", "independent edits");
            return;
        }
        Unix.Check(Native.Exchange(temp, path), "test exchange");
        if (name == "target-changed") Replace(path);
        if (name == "temp-changed") Replace(temp);
        if (name == "newer") File.WriteAllText(temp, "edited source");
        if (name == "only-current") File.WriteAllText(path, "edited current");
        if (name == "changed-same-size")
        {
            var mtime = File.GetLastWriteTimeUtc(temp);
            File.WriteAllText(temp, "edit");
            File.SetLastWriteTimeUtc(temp, mtime);
        }
        if (name is "both-old-later" or "both-new-later" or "permissions")
        {
            File.WriteAllText(temp, "edit A");
            File.WriteAllText(path, "edit B");
            var time = DateTime.UtcNow.AddDays(-1);
            File.SetLastWriteTimeUtc(temp, name == "both-old-later" ? time.AddMinutes(1) : time);
            File.SetLastWriteTimeUtc(path, name == "both-new-later" ? time.AddMinutes(1) : time);
            if (name == "permissions" && !OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead);
        }

        static Process Writer(string path, string content)
        {
            var child = Process.Start(new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                ArgumentList = { "-c", "exec 3<>\"$1\" || exit 1; echo ready; read -r line && printf '%s' \"$2\" >&3",
                    "writer", path, content },
            })!;
            Check(child.StandardOutput.ReadLine() == "ready", "writer ready");
            return child;
        }

        static void Replace(string path)
        {
            File.WriteAllText(path + ".other", "unrelated");
            File.Move(path + ".other", path, true);
        }
    }

    static void Read(string name)
    {
        string path = Original(name);
        var actual = (File.Exists(path) ? File.ReadAllText(path) : null, Temp(name) is string t ? File.ReadAllText(t) : null);
        (string?, string?) expected = name switch
        {
            "newer" => ("edited source", null),
            "changed-same-size" => ("edit", null),
            "only-current" => ("edited current", null),
            "replaced" or "temp-changed" => ("base", "unrelated"),
            "moved" => (null, "base"),
            "target-changed" => ("unrelated", "base"),
            "legacy" or "legacy-conflict" => ("base", "unverified"),
            "equal-time" or "both-old-later" or "both-new-later" or "permissions" => ("edit B", "edit A"),
            _ => ("base", null),
        };
        Check(actual == expected, $"{name}: expected {expected}, found {actual}");
    }
}
#endif
