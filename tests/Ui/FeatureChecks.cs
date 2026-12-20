using System.Security.Cryptography;
using System.Text.Json.Nodes;
using RomRedux;

static class FeatureChecks
{
    internal static List<HistoryEntry> History()
    {
        int[] gains = [412, -128, 286, 302, -205, 680, 110, -360, 512, 291, -103, 398];
        return gains.Select((gain, i) => new HistoryEntry
        {
            When = DateTime.Today.AddDays(i + 1 - gains.Length).AddHours(12),
            Action = gain < 0 ? "decompress" : "compress", Path = "Oyunlar",
            Before = 2L << 30, After = (2L << 30) - ((long)gain << 20),
            Files = 82, Changed = 69, Skipped = 13, Seconds = 14, Algorithm = "Lzx"
        }).ToList();
    }

    internal static Engine Progress() => new()
    {
        Working = true, Phase = "Sıkıştırılıyor", TotalBytes = 10L << 30, DoneBytes = 6L << 30,
        TotalFiles = 1250, DoneFiles = 750, CurrentFile = Path.Combine("Oyunlar", "Paketler", "data.bin")
    };

    internal static void Run(string root)
    {
        if (!Path.IsPathFullyQualified(root) || Path.Exists(root)) throw new IOException("Supply a new test folder.");
        Directory.CreateDirectory(root);
        string profile = Path.Combine(root, "profile", "memory.json");
        string target = Directory.CreateDirectory(Path.Combine(root, "Oyun & müzik")).FullName;
        string child = Directory.CreateDirectory(Path.Combine(target, "nested")).FullName;
        string file = Path.Combine(child, "private-file.bin");
        Memory.SharedFolder = Path.GetDirectoryName(profile);
        int checks = 0;
        void Require(bool expected, string label)
        {
            if (!expected) throw new InvalidOperationException(label);
            checks++;
            Console.WriteLine("UXPASS " + label);
        }
        void Sample(string path, bool random)
        {
            byte[] data = new byte[512 * 1024];
            if (random) new Random(1984).NextBytes(data);
            else Array.Fill<byte>(data, 65);
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(data);
            stream.Flush(true);
        }
        Sample(file, false);
        string Facts() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))) + File.GetLastWriteTimeUtc(file).Ticks;
        string before = Facts();
        Memory m = Memory.Load(profile);
        TargetResult Read()
        {
            using var lease = m.BeginOperation() ?? throw new IOException("preview lease");
            var list = m.CreateEngine().PreviewSelection(m.Targets, CancellationToken.None, m.PreviousReadings);
            if (m.RememberReadings(list) && !m.Save()) throw new IOException("preview save");
            return list.Single();
        }
        Require(m.CanProcess && !m.MeasureOnStartup, "default manual startup");
        m.Targets.Add(target);
        m.MeasureOnStartup = true;
        Require(m.Save() && Memory.Load(profile).MeasureOnStartup, "opt-in survives reload");
        var first = Read();
        Require(!first.ReusedEstimate && first.Reading != null && first.Files == 1 && first.EstimatedGain > 0, "fresh sample");
        Require(!File.ReadAllText(profile).Contains(Path.GetFileName(file)), "no child filenames persisted");
        m = Memory.Load(profile);
        var saved = m.LastReadings().SingleOrDefault().Reading;
        Require(saved != null && saved.Gain == first.EstimatedGain && saved.Path == target, "historical measurement after reload");
        var display = new SelectionPreview();
        display.Restore(target, saved!);
        Require(display.IncludesHistory([target]) && display.Summary([target], 1, false).Size == Fmt.Bytes(512 << 10), "historical label and size");
        var second = Read();
        Require(second.ReusedEstimate && second.Reading == first.Reading && second.EstimatedGain == first.EstimatedGain,
            "unchanged nested file reuses sample without refreshing its age");
        display.Remember(second, "measure", false);
        Require(!display.IncludesHistory([target]), "current label after verification");
        Require(!m.RememberReadings([second]), "no commit outside lease");
        Require(!m.CreateEngine().Measure([target], default).Single().ReusedEstimate &&
            !m.CreateEngine().Preview([target], default).Single().ReusedEstimate, "uncached non-UI inventory");
        Require(Facts() == before, "preview preserves contents and write time");
        Require(!((saved! with { MeasuredUtc = DateTime.UtcNow.AddDays(-8) }).Valid(DateTime.UtcNow)) &&
            !((saved with { MeasuredUtc = DateTime.UtcNow.AddHours(1) }).Valid(DateTime.UtcNow)), "expired and future entries ignored");
        bool cancelled = false;
        try { m.CreateEngine().PreviewSelection([target], new CancellationToken(true), m.PreviousReadings); }
        catch (OperationCanceledException) { cancelled = true; }
        Require(cancelled && m.PreviousReadings[target] == saved, "cancel has no partial commit");
        var write = File.GetLastWriteTimeUtc(file);
        File.Move(file, Path.Combine(root, "previous.bin"));
        Sample(file, true);
        File.SetLastWriteTimeUtc(file, write);
        var third = Read();
        Require(!third.ReusedEstimate && third.EstimatedGain < first.EstimatedGain && third.Logical == first.Logical,
            "same length and mtime replacement invalidates sample");
        string extra = Path.Combine(child, "more.bin");
        Sample(extra, false);
        var added = Read();
        Require(!added.ReusedEstimate && added.Files == 2 && added.Logical == (1 << 20), "nested addition invalidates sample");
        File.Move(extra, Path.Combine(root, "removed.bin"));
        var removed = Read();
        Require(!removed.ReusedEstimate && removed.Files == 1, "nested removal invalidates sample");
        var bytes = File.ReadAllBytes(profile);
        var json = JsonNode.Parse(bytes)!;
        json["Measurements"]!["Entries"]![0]!["Gain"] = 123;
        File.WriteAllText(profile, json.ToJsonString());
        var invalid = Memory.Load(profile);
        Require(invalid.CanProcess && !invalid.LastReadings().Any() && invalid.PreviousReadings.Count == 0,
            "corrupt cache discarded independently");
        json["Measurements"] = "obsolete";
        File.WriteAllText(profile, json.ToJsonString());
        Require(Memory.Load(profile) is { CanProcess: true, PreviousReadings.Count: 0 }, "unknown cache shape ignored");
        File.WriteAllBytes(profile, bytes);
        m = Memory.Load(profile);
        var stale = Memory.Load(profile);
        m.Excluded.Add(child);
        Require(m.Save() && m.PreviousReadings.Count == 0 && Memory.Load(profile).PreviousReadings.Count == 0,
            "protection change purges readings");
        Require(!stale.LastReadings().Any() && stale.IsStale && stale.BeginOperation() == null, "stale window cannot recall or measure");
        before = Facts();
        var hidden = Read();
        Require(!hidden.ReusedEstimate && hidden.Files == 0 && hidden.Logical == 0 && Facts() == before, "newly excluded descendant stays untouched");
        m.Excluded.Add(target);
        Require(m.Save() && Read() is { Unavailable: true, Reading: null } && !m.LastReadings().Any(), "protected root cannot use readings");
        m.Excluded.Clear();
        if (!m.Save()) throw new IOException("fixture restore");
        var latest = Read();
        DateTime stamp = Directory.GetLastWriteTimeUtc(target);
        Directory.Move(target, Path.Combine(root, "prior-tree"));
        Directory.CreateDirectory(target);
        Directory.SetLastWriteTimeUtc(target, stamp);
        Require(latest.Reading != null && !m.LastReadings().Any() && !Read().ReusedEstimate, "changed root identity invalidates previous display");
        m.Targets.Clear();
        Require(m.Save() && Memory.Load(profile).PreviousReadings.Count == 0, "removed targets leave no readings");

        var clock = new Activity();
        Require(clock.Speed(0, 100, .25) == 0 && Activity.Remaining(100, 25, 10, 1, false) == null, "rate warm-up");
        Require(clock.Speed(0, 100, 2) == 50 && clock.Speed(0, 200, 3) is > 50 and < 100, "smoothed rate");
        Require(clock.Speed(2, 20, 2) == 10 && Activity.Remaining(101, 20, 10, 2, false) == TimeSpan.FromSeconds(9), "stage reset and rounded ETA");
        Require(Activity.Remaining(100, 20, 10, 4, true) == null && Activity.Remaining(0, 20, 10, 4, false) == null &&
            Activity.Remaining(20, 20, 10, 4, false) == null && Activity.Remaining(100, 20, double.NaN, 4, false) == null,
            "no ETA on pause, missing total, completion or invalid rate");
        var engine = Progress();
        var progress = clock.Read(engine);
        Require(progress.PerMille == 600 && progress.Detail == engine.CurrentFile && progress.Summary.Contains(Fmt.Bytes(engine.DoneBytes)),
            "byte progress and current file");
        engine.Working = false;
        engine.TotalTargets = 3;
        engine.FinishedTargets = 1;
        Require(clock.Read(engine).PerMille == 333 && clock.Read(new Engine()).PerMille == null, "scan shows known targets only");

        var today = DateTime.Today;
        var graph = new Savings();
        var history = History();
        graph.Update(history, today, 0, false);
        long net = history.TakeLast(7).Sum(h => h.Before - h.After);
        Require(graph.Points.Length == 7 && graph.Points[0].From == today.AddDays(-6) && graph.Value(6) == net, "7-day net of compression and restore");
        Require(graph.Hit(graph.X(2, 860), 860) == 2 && graph.Hit(0, 860) == -1 && graph.Move(-1) && graph.Focus == 6 &&
            graph.Move(-1) && graph.Focus == 5 && graph.Caption.Contains(graph.Points[5].Date), "chart pointer and keyboard");
        graph.Update(history, today, 1, true);
        Require(graph.Focus == -1 && graph.Points.Length == 30 && graph.Value(28) == -(103L << 20) &&
            graph.Low < 0 && graph.Y(graph.Low, 120) > graph.Y(0, 120), "30-day negative bars and baseline");
        graph.Update(history, today, 2, false);
        Require(graph.Points.Length == 45 && graph.Points[^1].Through == today && graph.Value(44) == history.Sum(h => h.Before - h.After),
            "90-day bounded buckets preserve totals");
        history.Add(new HistoryEntry { When = today, Before = 1234 });
        history.Add(new HistoryEntry { When = today.AddDays(1), Before = 99 });
        graph.Update(history, today, 3, true);
        Require(graph.Points.Length == 12 && graph.Points[^1].Delta == (398L << 20) + 1234, "all history aggregates by day without future events");
        graph.Update([new HistoryEntry { When = today.AddYears(-1), Before = 512 }], today, 0, false);
        Require(graph.Points.Length == 0 && !graph.Move(1), "empty period");
        graph.Update([new HistoryEntry { When = today, Before = 3, After = 3 }], today, 3, false);
        Require(graph.Axis.SequenceEqual([0L]) && double.IsFinite(graph.Y(0, 110)) && graph.Hit(graph.X(0, 800), 800) == 0, "single zero day");
        graph.Update([], today, 3, false);
        Require(graph.Points.Length == 0 && graph.Focus < 0, "cleared history clears graph");
        Console.WriteLine($"Feature checks passed. {checks} checks.");
    }
}
