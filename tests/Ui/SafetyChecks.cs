using System.Security.Cryptography;
using RomRedux;

static class SafetyChecks
{
    static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        Console.WriteLine($"PASS {label}");
    }

    public static void Space()
    {
        const long MiB = 1 << 20;
        var mac = Engine.RestorePlan([(1536 * MiB, 1024 * MiB)], 1100 * MiB, 4, true, true);
        Check(mac.Need == 2048 * MiB, "APFS reserves space for the complete temporary file plus 512 MiB");
        var btrfs = Engine.RestorePlan([(4096 * MiB, 4096 * MiB)], 1024 * MiB, 4, true, false);
        Check(btrfs.Need == 4608 * MiB, "Btrfs does not credit unreliable statx allocation");
        var ntfs = Engine.RestorePlan([(4096 * MiB, 3072 * MiB)], 1600 * MiB, 4, false, true);
        Check(ntfs.Need == 1536 * MiB && ntfs.Workers == 4, "WOF keeps the in-place rule");
        (long, long)[] pair = [(1024 * MiB, 768 * MiB), (1024 * MiB, 768 * MiB)];
        var two = Engine.RestorePlan(pair, 2560 * MiB, 2, true, true);
        var one = Engine.RestorePlan(pair, 1792 * MiB, 2, true, true);
        Check(two.Need == 2560 * MiB && two.Workers == 2, "peak includes both concurrent copies");
        Check(one.Need == 1792 * MiB && one.Workers == 1, "APFS reduces concurrency on a tight disk");
        var rounded = Engine.RestorePlan([(4097, 8192), (8192, 0)], long.MaxValue, 1, false, true);
        Check(rounded.Need == Engine.DecompressReserve + 8192, "padding never reduces the reserve");
        Check(Engine.RestorePlan([(long.MaxValue, 0)], 1, 2, true, false).Need == long.MaxValue,
            "saturating space arithmetic");
        Check(SelectionPreview.Rank("second", ["second"]) < SelectionPreview.Rank("first", ["second"]),
            "checked disk before other disks");
    }

#if UNIX_TESTS
    // Run only on a new, capacity-limited test image. Never fill a host disk.
    public static void LowSpace(string target)
    {
        const long MiB = 1 << 20;
        var drive = new DriveInfo(Native.VolumeOf(Path.GetFullPath(target)));
        Check(drive.TotalSize is > 96 * MiB and <= 512 * MiB && drive.AvailableFreeSpace > 32 * MiB,
            "dedicated small filesystem");
        var root = Directory.CreateDirectory(Path.Combine(target, $"restore-space-{Guid.NewGuid():N}")).FullName;
        Unix.Journal.TestFolder = Path.Combine(root, "journal");
        string path = Path.Combine(root, "original.bin");
        byte[] source = new byte[4 * MiB];
        for (int i = 0; i < source.Length; i++) source[i] = (byte)(65 + i % 23);
        File.WriteAllBytes(path, source);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
        var engine = new Engine { MinGain = 1 };
        var ct = CancellationToken.None;
        Check(engine.Compress([path], Platform.Algorithms[0].Value, ct).Single().Changed == 1 &&
            Native.Probe(path, source.Length).Compressed, "compressed control on the test image");
        Native.Flush(drive.Name);
        Check(Native.Stat(path, out var original), "original identity");
        long before = drive.AvailableFreeSpace;
        bool refused = false;
        try { engine.Decompress([path], ct); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("yer yok", StringComparison.Ordinal))
        {
            Console.WriteLine(ex.Message);
            refused = true;
        }
        Native.Flush(drive.Name);
        long after = drive.AvailableFreeSpace;
        Console.WriteLine($"Volume={drive.Name} total={drive.TotalSize} freeBefore={before} freeAfter={after}");
        Check(refused && Native.Stat(path, out var now) && original.Untouched(now) &&
            Native.Probe(path, source.Length).Compressed && source.AsSpan().SequenceEqual(File.ReadAllBytes(path)),
            "restore refused before changing the original, its contents or its compression");
        Check(!Directory.EnumerateFiles(root, ".romredux~*.tmp").Any() && after >= before - MiB,
            "no temporary copy or significant loss of free space");
        Console.WriteLine("Low-space checks passed.");
    }

    public static void Paths(string target)
    {
        string root = Path.Combine(target, $"safety-{Guid.NewGuid():N}");
        string secret = Path.Combine(root, "protected"), child = Path.Combine(secret, "child");
        string path = Path.Combine(child, "test.bin"), shortcut = Path.Combine(root, "link");
        Directory.CreateDirectory(child);
        Unix.Journal.TestFolder = Path.Combine(target, "safety-journal");
        File.WriteAllBytes(path, new byte[1 << 20]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
        string Hash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        string before = Hash();
        var ct = CancellationToken.None;
        var method = Platform.Algorithms[0].Value;
        Directory.CreateSymbolicLink(shortcut, secret);
        string[] links = [shortcut, Path.Combine(shortcut, "child"), Path.Combine(shortcut, "child", "test.bin")];
        var guard = new Engine([secret]) { MinGain = 1 };
        Check(links.All(guard.IsProtected), "protected link and all descendants");
        Check(guard.Preview(links, ct).All(x => x.Unavailable && x.Files == 0), "linked subtree not sampled");
        Check(guard.Suggest(ct, [shortcut]).Count == 0, "linked scan root rejected");
        Check(guard.Compress(links, method, ct).All(x => x.Files == 0), "no compression through links");
        Check(guard.Measure([root], ct)[0].Files == 0, "parent scan excludes both names");
        var normal = new Engine();
        Check(normal.Compress([child], method, ct)[0].Changed == 1, "positive compression control");
        Check(guard.Decompress(links, ct).All(x => x.Files == 0) &&
            Native.Probe(path, 1 << 20).Compressed, "no restore through links");
        Check(normal.Decompress([child], ct)[0].Changed == 1 && Hash() == before, "control restore and hash");
        var memory = new Memory { Targets = [child, links[1], path, secret, secret + "/"] };
        foreach (string p in memory.Targets) memory.History.Add(new HistoryEntry { Action = "compress", Path = p });
        Check(Recompress.Candidates(memory).SequenceEqual([secret]), "weekly task measures one parent only");
        memory.Excluded.Add(secret);
        Check(Recompress.Candidates(memory).Count == 0, "weekly task removes newly protected targets");
        string reserved = Path.Combine(child, ".romredux~sample.tmp");
        File.WriteAllBytes(reserved, new byte[65536]);
        Check(normal.Preview([child], ct)[0].Files == 1 &&
            normal.Preview([reserved], ct)[0].Unavailable, "temporary journal copies excluded from preview");
        File.Delete(reserved);
        Directory.Delete(shortcut);
        File.Delete(path);
        Directory.Delete(child);
        Directory.Delete(secret);
        Directory.Delete(root);
        Check(Platform.Recover().Count == 0, "safety test journal cleared");
        Console.WriteLine("All path checks passed.");
    }
#endif
}
