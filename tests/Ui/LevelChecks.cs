#if UNIX_TESTS && !MAC_TESTS
using RomRedux;

/// <summary>
/// Whether a ZSTD level really reaches the disk: the same program files are compressed at three levels and the
/// room Btrfs reports is compared. On a kernel without levels all three must end up as the default.
/// </summary>
static class LevelChecks
{
    const long MiB = 1 << 20;

    public static void Run(string target)
    {
        string root = Directory.CreateDirectory(Path.Combine(target, $"level-{Guid.NewGuid():N}")).FullName;
        try
        {
            var drive = new DriveInfo(Native.VolumeOf(root));
            byte[] data = Sample(24 * (int)MiB);
            bool takesLevel = Native.LevelSupported;
            FreshlyWritten(root, data);
            Console.WriteLine($"Kernel {Environment.OSVersion.Version}, levels {(takesLevel ? "supported" : "not supported")}");
            var saved = new Dictionary<int, long>();
            foreach (int level in new[] { 1, Native.DefaultZstdLevel, Native.MaxZstdLevel })
            {
                string path = Path.Combine(root, $"level-{level}.bin");
                File.WriteAllBytes(path, data);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
                Native.Flush(drive.Name);
                Native.ZstdLevel = level;
                var engine = new Engine();
                long estimate = engine.Preview([path], CancellationToken.None).Single().EstimatedGain ?? 0;
                long before = drive.TotalFreeSpace;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                TargetResult packed = engine.Compress([path], Algorithm.Zstd, CancellationToken.None).Single();
                Native.Flush(drive.Name);
                saved[level] = drive.TotalFreeSpace - before;
                Console.WriteLine($"level {level}: saved {saved[level] / 1024} KiB, estimated {estimate / 1024} KiB, {clock.Elapsed.TotalSeconds:0.0} s");
                Check(packed is { Changed: 1, Failed: 0 }, $"level {level} compressed");
                Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(data), $"level {level} content unchanged");
                Check(Math.Abs(estimate - saved[level]) <= saved[level] / 5, $"level {level} estimate within 20%");
            }
            Check(Native.LevelSupported == takesLevel, "kernel answer matches its version");
            long low = saved[1], middle = saved[Native.DefaultZstdLevel], high = saved[Native.MaxZstdLevel];
            if (takesLevel) Check(low < middle && middle < high, "a higher level saves more");
            else Check(Math.Abs(high - low) < MiB / 4, "all levels fall back to the default");
            Console.WriteLine("ZSTD level checks passed.");
        }
        finally
        {
            Native.ZstdLevel = Native.DefaultZstdLevel;
            Directory.Delete(root, true);
        }
    }

    /// <summary>A copied file keeps its old date while its data may still be only in memory: it must compress all the same.</summary>
    static void FreshlyWritten(string root, byte[] data)
    {
        string path = Path.Combine(root, "fresh.bin");
        File.WriteAllBytes(path, data.AsSpan(0, 4 * (int)MiB).ToArray());
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
        TargetResult packed = new Engine().Compress([path], Algorithm.Zstd, CancellationToken.None).Single();
        Check(packed is { Changed: 1, Failed: 0 } && Native.Probe(path, 4 * MiB).Compressed, "data not yet on disk is compressed");
    }

    /// <summary>The computer's own programs, one after the other: real data whose size depends on the level.</summary>
    static byte[] Sample(int size)
    {
        var data = new byte[size];
        int filled = 0;
        foreach (string path in Directory.EnumerateFiles("/usr/bin").Order(StringComparer.Ordinal))
        {
            if (filled == size) break;
            try
            {
                if (new FileInfo(path).LinkTarget is not null) continue;
                using FileStream file = File.OpenRead(path);
                filled += file.ReadAtLeast(data.AsSpan(filled), size - filled, throwOnEndOfStream: false);
            }
            catch (UnauthorizedAccessException) { }
        }
        Check(filled == size, "sample data");
        return data;
    }

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
        Console.WriteLine("PASS " + detail);
    }
}
#endif
