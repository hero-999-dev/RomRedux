#if UNIX_TESTS
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RomRedux;

// Use a separate, disposable directory on the filesystem being tested. The
// optional Btrfs probe requires compsize and permission to inspect extents.
static class RetentionChecks
{
    static string Command(string program, params string[] arguments)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true };
        info.Environment["LC_ALL"] = "C";
        foreach (string a in arguments) info.ArgumentList.Add(a);
        using var child = Process.Start(info) ?? throw new IOException(program);
        var output = child.StandardOutput.ReadToEndAsync();
        if (!child.WaitForExit(60000)) { child.Kill(); throw new TimeoutException(program); }
        if (child.ExitCode != 0) throw new IOException(program + " failed");
        return output.GetAwaiter().GetResult().Trim();
    }

    internal static void Run(string parent, bool extents)
    {
        if (!Path.IsPathFullyQualified(parent) || !Directory.Exists(parent) ||
            new DirectoryInfo(parent).LinkTarget != null || (extents && !OperatingSystem.IsLinux()))
            throw new ArgumentException("Supply an isolated local test directory.");
        if (Platform.Refusal(parent, new Engine()) is { } why) throw new IOException(why);
        var root = Directory.CreateDirectory(Path.Combine(parent, "rr-read-" + Guid.NewGuid().ToString("N")));
        Memory.SharedFolder = Path.Combine(root.FullName, "profile");
        Unix.Journal.TestFolder = Path.Combine(root.FullName, "journal");
        const int lines = 32768, passes = 12;
        const string token = "romredux-search-token";
        byte[] bytes = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(token.PadRight(63) + "\n", lines)));
        string expected = Convert.ToHexString(SHA256.HashData(bytes));
        var engine = new Engine();
        foreach (var method in Platform.Algorithms.Select(a => a.Value))
        {
            string file = Path.Combine(root.FullName, method + ".txt");
            using (var stream = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            string Digest() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            bool Packed() => engine.Measure([file], default).Single() is { AlreadyCompressed: 1, Files: 1 };
            string? Blocks() => extents ? Command("/usr/sbin/compsize", "-b", file) : null;
            void Check(bool ok, string step)
            {
                if (!ok) throw new InvalidOperationException(method + " " + step);
            }
            var result = engine.Compress([file], method, default).Single();
            Check(result is { Changed: 1, Failed: 0 } && Packed() && Digest() == expected, "initial compression");
            var stamp = File.GetLastWriteTimeUtc(file);
            string? before = Blocks();
            for (int i = 0; i < passes; i++)
            {
                Check(Command("/usr/bin/grep", "-cF", token, file) == lines.ToString(), "full search");
                Check(Packed() && File.GetLastWriteTimeUtc(file) == stamp, "retention after search");
            }
            Check(engine.Preview([file], default).Single().AlreadyCompressed == 1, "preview");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { }
            var afterSearch = Blocks();
            Check(before == afterSearch && Digest() == expected && Packed(), "read-only control");

            // Writable opens and small writes are observations, not portable
            // assumptions. A single Btrfs file can contain mixed extents.
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { }
            bool packedAfterOpen = Packed();
            string? afterOpen = Blocks();
            Check(Digest() == expected, "open without changes");
            var edited = (byte[])bytes.Clone();
            edited[17] ^= 1;
            using (var stream = File.Open(file, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                stream.Position = 17;
                stream.WriteByte(edited[17]);
                stream.Flush(true);
            }
            bool packedAfterWrite = Packed();
            string? afterWrite = Blocks();
            Check(Digest() == Convert.ToHexString(SHA256.HashData(edited)), "one changed byte");
            Console.WriteLine("RRREAD " + JsonSerializer.Serialize(new
            {
                method = method.ToString(), size = bytes.Length, passes, matches = lines,
                before, afterSearch, packedAfterOpen, afterOpen, packedAfterWrite, afterWrite
            }));
        }
        Console.WriteLine("All search retention checks passed.");
    }
}
#endif
