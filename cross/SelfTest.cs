using System.Security.Cryptography;
using System.Text;

namespace RomRedux;

/// <summary>
/// A trial run on files it writes itself: compress, check every byte and the file's times and rights, open back,
/// check again, and see that nothing was left beside them. Made for a new Mac or Linux computer before real folders.
/// </summary>
static class SelfTest
{
    static int failures;

    public static int Run(string parent)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (new Engine().IsProtected(parent))
        {
            Console.WriteLine("HATA: " + L.T("Bu yol Korunanlar listesinde."));
            return 2;
        }
        string folder = Path.Combine(Engine.Normalize(parent), $"run-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        Console.WriteLine($"RomRedux deneme · {Platform.System} · {folder}");
        if (Platform.Refusal(folder, new Engine()) is { } why)
        {
            Console.WriteLine("HATA: " + why);
            Directory.Delete(folder);
            return 2;
        }
#if MAC || LINUX
        Unix.Journal.TestFolder = Path.Combine(folder, Unix.TempPrefix + "selftest");
#endif

        var files = new Dictionary<string, byte[]>
        {
            ["metin.txt"] = Repeat("RomRedux sınama satırı, sıkışmaya uygun bir metin. 0123456789\n", 6 << 20),
            ["kucuk-metin.txt"] = Repeat("az ama sıkışır ", 20_000),
            ["rastgele.bin"] = RandomNumberGenerator.GetBytes(3 << 20),
            ["kucuk.txt"] = Encoding.UTF8.GetBytes("çok küçük, dokunulmaz"),
            ["bos.txt"] = [],
            [Path.Combine("alt klasör", "ünlü dosya adı.txt")] = Repeat("ğüşıöç ĞÜŞİÖÇ ", 1 << 20),
        };
        // Files written just now are left alone by design: these carry a day-old time, as files at rest do.
        DateTime old = DateTime.UtcNow.AddDays(-1).AddTicks(-1234567);
        foreach (var (name, data) in files)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
            File.SetLastWriteTimeUtc(path, old);
        }
        var before = files.ToDictionary(f => f.Key, f => Facts(Path.Combine(folder, f.Key)));

        TargetResult preview = new Engine().Preview([folder], CancellationToken.None)[0];
        Expect(preview.Logical == files.Values.Sum(f => f.LongLength), "önizlemede toplam boyut doğru");
        Expect(preview.EstimatedGain > 0 && preview.EstimatedGain <= preview.Loose, "örneklerden kazanç tahmini alındı");
        Same(folder, before, "önizlemeden sonra");

        // Every method the window offers, one after the other on the same files.
        foreach (var (method, _) in Platform.Algorithms)
            if (!Round(folder, before, preview, method, method.ToString())) return 1;
#if LINUX
        // A kernel older than 6.15 refuses the level before it touches the file; the default level must then do the work.
        bool takesLevel = Native.LevelSupported;
        Native.LevelSupported = true;
        Native.ZstdLevel = Native.MaxZstdLevel;
        bool levelRound = Round(folder, before, preview, Algorithm.Zstd, $"Zstd, seviye {Native.MaxZstdLevel}");
        Expect(Native.LevelSupported == takesLevel, takesLevel
            ? "çekirdek seviyeyi kabul etti"
            : "çekirdek seviyeyi geri çevirdi, varsayılan seviyeyle sıkıştırıldı");
        Native.ZstdLevel = Native.DefaultZstdLevel;
        if (!levelRound) return 1;
#endif

        List<string> left = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetFileName(p).StartsWith(".romredux~", StringComparison.Ordinal)).ToList();
        Expect(left.Count == 0, "yanında geçici kopya kalmadı");
        Expect(Platform.Recover().Count == 0, "yarım iş kaydı boş");

        Console.WriteLine(failures == 0 ? "SONUÇ: hepsi tuttu." : $"SONUÇ: {failures} denetim tutmadı; klasör incelensin diye bırakıldı.");
        if (failures == 0) Directory.Delete(folder, true);
        return failures == 0 ? 0 : 1;
    }

    /// <summary>One method: compress, check, open back, check. False only when opening back could not be tried.</summary>
    static bool Round(string folder, Dictionary<string, Fact> before, TargetResult preview, Algorithm method, string label)
    {
        Console.WriteLine($"Sıkıştırılıyor ({label})…");
        TargetResult packed = new Engine().Compress([folder], method, CancellationToken.None)[0];
        Console.WriteLine($"  {packed.Changed} sıkıştırıldı · {packed.Skipped} atlandı · {packed.Failed} başarısız");
        foreach (Failure f in packed.Failures) Console.WriteLine($"  başarısız: {f.Path}: {f.Reason}");
        Expect(packed.Failed == 0, "hiçbir dosya başarısız olmadı");
        Expect(packed.Changed >= 2, "metin dosyaları sıkıştırıldı");
        Expect(Compressed(folder, "metin.txt"), "metin.txt sıkıştırılmış görünüyor");
        Expect(!Compressed(folder, "rastgele.bin"), "rastgele veri olduğu gibi kaldı");
        Same(folder, before, "sıkıştırmadan sonra");

        Console.WriteLine("Geri açılıyor…");
        TargetResult opened;
        try { opened = new Engine().Decompress([folder], CancellationToken.None, preview: true)[0]; }
        catch (InvalidOperationException e)
        {
            Console.WriteLine($"HATA: {e.Message}");
            return false;
        }
        Console.WriteLine($"  {opened.Changed} geri açıldı · {opened.Skipped} atlandı · {opened.Failed} başarısız");
        foreach (Failure f in opened.Failures) Console.WriteLine($"  başarısız: {f.Path}: {f.Reason}");
        Expect(opened.Failed == 0, "geri açmada hiçbir dosya başarısız olmadı");
        Expect(opened.EstimatedGain > 0 && opened.EstimatedGain <= opened.Logical, "geri açmadan sonra tahmin yenilendi");
        if (!Native.PerFileSizes)
            Expect(Math.Abs(opened.DiskAfter - preview.DiskBefore) <= opened.Files * Native.ClusterSize,
                "geri açılan alan diskteki boyuta ikinci kez eklenmedi");
        Expect(!Compressed(folder, "metin.txt"), "metin.txt artık sıkıştırılmamış");
        Same(folder, before, "geri açmadan sonra");
        return true;
    }

    static byte[] Repeat(string text, int size)
    {
        byte[] one = Encoding.UTF8.GetBytes(text);
        var data = new byte[size];
        for (int i = 0; i < size; i++) data[i] = one[i % one.Length];
        return data;
    }

    record Fact(string Hash, long Length, DateTime Modified, UnixFileMode Mode);

    static Fact Facts(string path)
    {
        using FileStream s = File.OpenRead(path);
        string hash = Convert.ToHexString(SHA256.HashData(s));
        return new Fact(hash, s.Length, File.GetLastWriteTimeUtc(path), OperatingSystem.IsWindows() ? 0 : File.GetUnixFileMode(path));
    }

    static bool Compressed(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        return Native.Probe(path, new FileInfo(path).Length).Compressed;
    }

    static void Same(string folder, Dictionary<string, Fact> before, string when)
    {
        foreach (var (name, was) in before)
        {
            Fact now = Facts(Path.Combine(folder, name));
            Expect(now.Hash == was.Hash && now.Length == was.Length, $"{name}: içerik aynı ({when})");
            Expect(now.Modified == was.Modified, $"{name}: değiştirme zamanı aynı ({when})");
            Expect(now.Mode == was.Mode, $"{name}: izinler aynı ({when})");
        }
    }

    static void Expect(bool ok, string what)
    {
        Console.WriteLine((ok ? "  TAMAM  " : "  HATA   ") + what);
        if (!ok) failures++;
    }
}
