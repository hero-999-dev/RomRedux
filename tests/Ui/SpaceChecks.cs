using System.Reflection;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RomRedux;

// Exercise real inventory and the shared window in a private test area. Only
// display fixtures use invented sizes. No background task or external service.
static class SpaceChecks
{
    internal static void Run(string root)
    {
        if (!Path.IsPathFullyQualified(root) || Path.Exists(root)) throw new IOException("Supply a new test folder.");
        Directory.CreateDirectory(root);
        Memory.SharedFolder = Path.Combine(root, "profile");
        string profile = Path.Combine(Memory.SharedFolder, "memory.json");
        var memory = Memory.Load(profile);
        int checks = 0;
        void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
            checks++;
        }
        static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        string docs = Directory.CreateDirectory(Path.Combine(root, "Library")).FullName;
        string child = Directory.CreateDirectory(Path.Combine(docs, "Daily")).FullName;
        string spare = Directory.CreateDirectory(Path.Combine(root, "Library2")).FullName;
        string secret = Directory.CreateDirectory(Path.Combine(docs, "Private")).FullName;
        string file = Path.Combine(child, "private-file.bin");
        string forbidden = Path.Combine(secret, "excluded.bin");
        File.WriteAllBytes(file, new byte[64 << 10]);
        File.WriteAllBytes(forbidden, new byte[1 << 20]);
        File.WriteAllBytes(Path.Combine(spare, "sample.bin"), new byte[32 << 10]);
        string original = Hash(file), untouched = Hash(forbidden);
        var yesterday = DateTime.Now.AddDays(-1);
        memory.Targets.AddRange([child, docs, spare, secret]);
        memory.Excluded.Add(secret);
        foreach (string path in memory.Targets)
            memory.History.Add(new HistoryEntry { When = yesterday, Path = path, Action = "compress", Files = 1, After = 4096 });
        memory.History.Add(new HistoryEntry { Path = Path.Combine(root, "history-only"), Action = "compress", When = yesterday });
        Require(memory.Save(), "save fixture");
        memory = Memory.Load(profile);
        SpaceReview Inspect(CancellationToken token = default)
        {
            using var lease = memory.BeginOperation() ?? throw new IOException("No review lease");
            return SpaceReview.Measure(memory, memory.CreateEngine(), Recompress.Candidates(memory), token);
        }
        var previous = Hash(profile);
        var first = Inspect();
        Require(first.Rows.Count == 2 && first.Rows.All(r => r.Comparable), "only accessible listed roots");
        Require(first.Summary.Contains(L.F("Ayrı karşılaştırılamayan hedefler  {0:N0} (iç içe, erişilemiyor veya kapsam değişti)", 2)) &&
            !first.Summary.Contains(secret), "count omitted targets without listing names");
        using (var lease = memory.BeginOperation() ?? throw new IOException("No review lease"))
        {
            var extra = memory.CreateEngine();
            var filtered = SpaceReview.Measure(memory, extra, [docs, docs, child, memory.History.Last().Path], default);
            Require(filtered.Rows.Count == 1 && extra.TotalTargets == 1 &&
                filtered.Rows[0].Current.Path == docs, "ignore history-only, duplicate and overlapping paths");
        }
        var one = first.Rows.Single(r => r.Current.Path == docs);
        Require(one.Current is { Logical: 65536, Files: 1, Reading: null, EstimatedGain: null } &&
                one.Current.Scope?.Length == 64, "metadata without excluded child, samples or cache");
        Require(one.LogicalChange == null && one.SavingsChange == null && one.PackedChange == null,
            "old missing fields remain unknown");
        Require(first.Rows.All(r => r.Current.Path != child && r.Current.Path != secret), "no overlap");
        Require(first.Details("LiBrArY2").Contains(spare) && !first.Details("Daily").Contains(child) &&
            first.Details("no such target") == L.T("Eşleşen hedef yok."), "in-memory search");
        Require(!first.Details().Contains("excluded.bin") && !first.Details().Contains("private-file.bin") &&
            !File.ReadAllText(profile).Contains("private-file.bin"), "no child inventory saved or displayed");
        Require(previous == Hash(profile) && memory.CanProcess, "review did not write profile");
        bool cancelled = false;
        try { Inspect(new CancellationToken(true)); } catch (OperationCanceledException) { cancelled = true; }
        Require(cancelled && previous == Hash(profile), "cancel releases review lock");
        string legacyDetails = first.Details();
        foreach (var row in first.Rows)
        {
            row.Previous.Scope = row.Current.Scope;
            row.Previous.LogicalBytes = row.Current.Logical;
            row.Previous.PackedFiles = row.Current.AlreadyCompressed;
            row.Previous.After = row.Current.DiskBefore;
        }
        Require(memory.Save(), "history measurements");
        memory = Memory.Load(profile);
        var stable = Inspect();
        Require(stable.Rows.All(r => r.Comparable && r.LogicalChange == 0 && r.PackedChange == 0 &&
            (!Native.PerFileSizes || r.DiskChange == 0 && r.SavingsChange == 0)), "no drift on repeat");
        Require(stable.Rows.All(r => r.Current.Activity is { Unknown: 0 }), "valid timestamp records");
        Require(stable.Details().Contains(L.F("Dosya sayısı  {0:N0} → {1:N0}", 1, 1)) &&
            stable.Details().Contains(L.F("Sıkıştırılmış görünen dosyalar  {0:N0} → {1:N0}", one.Current.AlreadyCompressed, one.Current.AlreadyCompressed)) &&
            stable.Details().Contains(L.T("Disk tasarrufundaki değişim")) == Native.PerFileSizes &&
            !legacyDetails.Contains(L.T("Disk tasarrufundaki değişim")), "per-target changes only with a baseline");
        File.WriteAllBytes(Path.Combine(child, "index.bin"), new byte[512 << 10]);
        var added = Inspect().Rows.Single(r => r.Current.Path == docs);
        Require(added.LogicalChange == 512 << 10 && added.Current.Activity is { } a &&
            a.NewBytes + a.EditedBytes == added.Current.Logical, "growth and disjoint time buckets");
        Require(added.Current.Activity!.RecentCandidates <= added.Current.Loose &&
            added.Current.Loose <= added.Current.Logical, "candidate upper bound");
        Require(Hash(file) == original && Hash(forbidden) == untouched, "read-only review");
        // A repeat that left files undone measured nothing new: the last complete run stays the baseline.
        var complete = Inspect().Rows.Single(r => r.Current.Path == docs).Previous;
        memory.History.Add(new HistoryEntry { When = DateTime.Now, Path = docs, Action = "compress", Repeated = true,
            Files = 2, Failed = 1, Busy = 1, After = complete.After + (1 << 20), Scope = complete.Scope });
        var unfinished = Inspect().Rows.Single(r => r.Current.Path == docs);
        Require(ReferenceEquals(unfinished.Previous, complete) && unfinished.LogicalChange == 512 << 10,
            "unfinished repeat is not a new baseline");
        memory.History[^1].Failed = 0;
        Require(ReferenceEquals(Inspect().Rows.Single(r => r.Current.Path == docs).Previous, memory.History[^1]),
            "finished repeat is the new baseline");
        memory.History.RemoveAt(memory.History.Count - 1);
        memory.Excluded.Add(child);
        Require(memory.Save() && Inspect().Rows.All(r => !r.Comparable), "scope change invalidates trend");
        memory.Excluded.Remove(child);
        Require(memory.Save(), "remove fixture exclusion");
        Directory.Move(spare, spare + "-old");
        Directory.CreateDirectory(spare);
        Require(!Inspect().Rows.Single(r => r.Current.Path == spare).Comparable, "replaced folder invalidates trend");
        memory.History.Add(new HistoryEntry { Path = docs, Action = "decompress", When = DateTime.Now });
        memory.History.Add(new HistoryEntry { Path = child, Action = "compress", Cancelled = true, When = DateTime.Now });
        Require(!Inspect().Rows.Any(r => r.Current.Path == docs || r.Current.Path == child), "no restored or cancelled target");
        var before = new HistoryEntry { Files = 1, PackedFiles = 1, LogicalBytes = 1 << 20, After = 4096, When = yesterday };
        var after = new TargetResult { Path = "Library", Files = 1, DiskBefore = 1 << 20, Logical = 1 << 20,
            Loose = 1 << 20, LooseFiles = 1 };
        var loss = new SpaceReview.Row(after, before, true);
        Require(loss.LogicalChange == 0 && loss.PackedChange == -1 &&
            (Native.PerFileSizes ? loss.DiskChange == 1044480 && loss.SavingsChange == -1044480 : loss.DiskChange == null && loss.SavingsChange == null),
            "stable contents with changed storage");
        SpaceReview Tell(HistoryEntry was, TargetResult now, bool same = true) => new(memory, [new SpaceReview.Row(now, was, same)], 0);
        var back = Tell(before, after);
        Require(back.CanRecompress && (Native.PerFileSizes
            ? back.Headline == L.F("Son sıkıştırmadan beri {0} geri doldu.", Fmt.Bytes(1044480)) && back.Grown.EndsWith("   Library")
            : back.Headline == L.T("Son sıkıştırmadan beri büyüyen klasör yok.")), "the headline is the room that came back");
        // Why it came back: compression that went, more data, or both. Never guessed for an older record.
        string lostAll = L.T("Tamamı kaybolan sıkıştırma: dosyalar yeniden yazılmış, örneğin bir oyun güncellenmiş, ya da yerlerine başka dosyalar gelmiş olabilir.");
        Require(back.Note.StartsWith(lostAll) == Native.PerFileSizes, "all of it is lost compression");
        var both = Tell(before, new TargetResult { Path = "Library", Files = 2, DiskBefore = 3 << 20, Logical = 3 << 20, Loose = 3 << 20, LooseFiles = 2 });
        Require(both.Note.StartsWith(L.F("Bunun {0} kadarı kaybolan sıkıştırma, {1} kadarı yeni ya da büyüyen dosyalar.",
            Fmt.Bytes(1044480), Fmt.Bytes(2 << 20))) == Native.PerFileSizes, "lost compression apart from new data");
        string only = L.F("Yeniden sıkıştırma adayı  {0:N0} dosya · {1}", 1, Fmt.Bytes(1 << 20));
        Require(Tell(before, new TargetResult { Path = "Library", Files = 2, DiskBefore = (1 << 20) + 4096, Logical = 2 << 20, AlreadyCompressed = 1,
            Loose = 1 << 20, LooseFiles = 1 }).Note == only, "new data alone is not called lost compression");
        Require(Tell(new HistoryEntry { Files = 1, After = 4096, When = yesterday }, after).Note == only, "an old record gives no cause");
        // The same bytes in another listed folder: one grew, one shrank, and no room was filled.
        SpaceReview Moved(long grew) => new(memory, [
            new SpaceReview.Row(new TargetResult { Path = "From", Files = 1, DiskBefore = 0, Logical = 0 },
                new HistoryEntry { Files = 2, PackedFiles = 0, LogicalBytes = 8 << 20, After = 8 << 20, When = yesterday }, true),
            new SpaceReview.Row(new TargetResult { Path = "To", Files = 2, DiskBefore = grew, Logical = grew },
                new HistoryEntry { Files = 1, PackedFiles = 0, LogicalBytes = 0, After = 0, When = yesterday }, true)], 0);
        string balance = L.F("Küçülen klasörler {0} boşalttı, büyüyenler {1} doldurdu.", Fmt.Bytes(8 << 20), Fmt.Bytes(8 << 20));
        var even = Moved(8 << 20);
        Require(even.Headline == L.T("Son sıkıştırmadan beri klasörler toplamda büyümedi.") && even.Note.StartsWith(balance) &&
            even.Grown.EndsWith("   To"), "a moved file fills no room");
        Require(Moved(11 << 20).Headline == L.F(Native.PerFileSizes ? "Son sıkıştırmadan beri {0} geri doldu." : "Son sıkıştırmadan beri klasörler {0} büyüdü.",
            Fmt.Bytes(3 << 20)), "the headline is the balance");
        // Two folders swap a compressed file for one that does not get smaller. No saving went, unless more was lost besides.
        SpaceReview Swapped(long lost) => new(memory, [
            new SpaceReview.Row(new TargetResult { Path = "One", Files = 1, DiskBefore = (8 << 20) + lost, Logical = (8 << 20) + lost },
                new HistoryEntry { Files = 1, PackedFiles = 1, LogicalBytes = (8 << 20) + lost, After = 0, When = yesterday }, true),
            new SpaceReview.Row(new TargetResult { Path = "Two", Files = 1, DiskBefore = 0, Logical = 8 << 20, AlreadyCompressed = 1 },
                new HistoryEntry { Files = 1, PackedFiles = 0, LogicalBytes = 8 << 20, After = 8 << 20, When = yesterday }, true)], 0);
        string part = L.F("Bunun {0} kadarı kaybolan sıkıştırma, {1} kadarı yeni ya da büyüyen dosyalar.", Fmt.Bytes(3 << 20), Fmt.Bytes(8 << 20));
        Require(!Swapped(0).Note.Contains(lostAll) && Swapped(3 << 20).Note.Contains(part) == Native.PerFileSizes, "a saving that only moved is not lost");
        var steady = Tell(before, new TargetResult { Path = "Library", Files = 1, DiskBefore = 4096, Logical = 1 << 20, AlreadyCompressed = 1 });
        Require(steady.Headline == L.T("Son sıkıştırmadan beri büyüyen klasör yok.") && steady.Grown == "" && !steady.CanRecompress &&
            steady.Note == L.T("Yeniden sıkıştırılacak dosya yok."), "nothing came back");
        var apart = Tell(before, after, same: false);
        Require(apart.Grown == "" && apart.Headline == apart.Summary, "no growth claimed without a baseline");
        var unsupported = new SpaceReview.Row(after, before, false);
        Require(unsupported.LogicalChange == null && unsupported.DiskChange == null && unsupported.PackedChange == null,
            "incomparable means unknown");
        var malformed = new SpaceReview.Row(after, new HistoryEntry { LogicalBytes = -1, PackedFiles = int.MaxValue, Files = 1 }, true);
        Require(malformed.PackedChange == null && malformed.LogicalChange == null, "invalid optional data");
        Require(new TargetResult { Unavailable = true }.PackedAfter(true) == null &&
            new TargetResult { Files = 8, Changed = 3, AlreadyCompressed = 2 }.PackedAfter(true) == 5,
            "baseline accounts for previous compression");
        Kept(Path.Combine(root, "kept"), Require);
        ValidateWindow(profile, yesterday, memory, Require);
        Console.WriteLine($"Space review passed. {checks} checks.");
    }

    // The last answer is kept, opens again without reading a folder, and never claims more than was looked at.
    static void Kept(string root, Action<bool, string> require)
    {
        string profile = Path.Combine(root, "profile", "memory.json"), store = Path.Combine(root, "profile", "review.json");
        string a = Directory.CreateDirectory(Path.Combine(root, "A")).FullName, b = Directory.CreateDirectory(Path.Combine(root, "B")).FullName;
        File.WriteAllBytes(Path.Combine(a, "one.bin"), new byte[64 << 10]);
        File.WriteAllBytes(Path.Combine(b, "two.bin"), new byte[64 << 10]);
        var memory = Memory.Load(profile);
        memory.Targets.AddRange([a, b]);
        void Compressed(string path, TargetResult? now = null) => memory.History.Add(new HistoryEntry { When = DateTime.Now.AddMinutes(-5), Path = path, Action = "compress",
            Files = 1, LogicalBytes = 64 << 10, PackedFiles = now?.AlreadyCompressed ?? 0, After = now?.DiskBefore ?? 64 << 10, Scope = now?.Scope });
        Compressed(a);
        Compressed(b);
        require(memory.Save(), "save the kept fixture");
        memory = Memory.Load(profile);
        (SpaceReview Review, DateTime Started) Look(params string[] paths)
        {
            using var lease = memory.BeginOperation() ?? throw new IOException("No review lease");
            DateTime started = DateTime.UtcNow;
            return (SpaceReview.Measure(memory, memory.CreateEngine(), [.. paths], default), started);
        }
        LastReview Last() => new(memory, memory.Targets);
        require(Last() is { FullUtc: null, Changed.Count: 0, Ready: false }, "nothing kept at first");
        var (one, when) = Look(a);
        require(SavedReview.Keep(memory, one, when, [a]) is { FullUtc: null } && Last() is { FullUtc: null, Ready: true, Never: 1 } some && some.LaterUtc == when &&
            some.Review().Rows.Single().Current.Path == a && some.Status.Contains(L.F("{0:N0} klasör henüz kontrol edilmedi.", 1)),
            "single folders are shown, and not called a full scan");
        var (full, began) = Look(a, b);
        require(SavedReview.Keep(memory, full, began) != null && File.Exists(store), "a full scan is kept");
        string text = File.ReadAllText(store);
        require(!text.Contains("one.bin") && !text.Contains("two.bin"), "no file name is kept");
        memory = Memory.Load(profile);
        var last = Last();
        require(last.FullUtc == began && last.LaterUtc == null && last.Changed.Count == 0 && last.Gaps == 2, "kept over a restart, and not called watched");
        require(last.Review().Full() == full.Full() && last.Review().Headline == full.Headline && last.Review().CanRecompress == full.CanRecompress,
            "the same answer without a scan");
        require(last.Status.EndsWith(L.T("Klasörler izlenmiyor. Sonraki değişiklikleri görmek için baştan tara.")), "it says that nothing is watched");
        // Only one folder is read again; the figures of the other one stand.
        File.WriteAllBytes(Path.Combine(a, "new.bin"), new byte[1 << 20]);
        File.WriteAllBytes(Path.Combine(b, "new.bin"), new byte[1 << 20]);
        var (part, later) = Look(a);
        var kept = SavedReview.Keep(memory, part, later, [a]);
        last = new LastReview(memory, memory.Targets, kept);
        var rows = last.Review().Rows;
        require(rows.Count == 2 && rows.Single(r => r.Current.Path == a).LogicalChange == 1 << 20 && rows.Single(r => r.Current.Path == b).LogicalChange == 0 &&
            last.FullUtc == began && last.LaterUtc == later, "a partial scan replaces one folder only");
        // A finished run after the scan: its own figures count, so nothing has come back.
        memory.History.Add(new HistoryEntry { When = DateTime.Now, Path = b, Action = "compress", Files = 2, LogicalBytes = (1 << 20) + (64 << 10), PackedFiles = 2, After = 4096, Scope = new string('A', 64) });
        last = Last();
        var fresh = last.Review().Rows.Single(r => r.Current.Path == b);
        require(fresh.LogicalChange == 0 && fresh.Current is { Files: 2, AlreadyCompressed: 2, LooseFiles: 0 } && last.Changed.Count == 0, "a new compression starts at zero");
        memory.History.Add(new HistoryEntry { When = DateTime.Now, Path = b, Action = "decompress", Files = 2 });
        require(!Last().Review().Rows.Any(r => r.Current.Path == b), "a restored folder is no longer compared");
        memory.History.RemoveRange(2, 2);
        memory.Excluded.Add(Path.Combine(b, "new.bin"));
        require(memory.Save() && Last().FullUtc == null, "other protected folders need a new scan");
        memory.Excluded.Clear();
        require(memory.Save(), "drop the fixture protection");
        (full, began) = Look(a, b);
        SavedReview.Keep(memory, full, began);
        memory.History.RemoveAt(1);
        require(memory.Save(), "delete a record");
        SavedReview.Prune(memory);
        text = File.ReadAllText(store);
        require(SavedReview.Read(memory)!.Entries.Single().Path == a, "a deleted record takes its figures along");
        foreach (string damaged in new[] { "", "{", "null", "[]", "{\"Protection\":null}", text.Replace("\"Files\":2", "\"Files\":-2"), text.Replace("\"Entries\":[", "\"Entries\":[null,") })
        {
            File.WriteAllText(store, damaged);
            var read = Last();
            require(read.Review().Rows.All(r => r.Current.Files > 0), "a damaged file is no answer");
        }
    }

    static void ValidateWindow(string profile, DateTime when, Memory memory, Action<bool, string> require)
    {
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont().SetupWithoutStarting();
        foreach (var (language, _) in L.Languages)
        {
            Environment.SetEnvironmentVariable("ROMREDUX_LANG", language);
            var main = new MainWindow(profile) { Width = 860, Height = 580 };
            main.Show();
            Dispatcher.UIThread.RunJobs();
            var data = Enumerable.Range(1, 25).Select(n => new SpaceReview.Row(
                new TargetResult { Path = "Example " + n, Files = 12, DiskBefore = n * (1L << 30), Logical = n * (1L << 30), Loose = n * 8192, LooseFiles = n % 6 },
                new HistoryEntry { When = when, Files = 10, LogicalBytes = 8192, After = 8192, PackedFiles = 3 }, true)).ToList();
            var review = new SpaceReview(memory, data, 0);
            require(review.Rows.First().Current.Path == "Example 25", "largest growth first");
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant = theme;
                var box = (Window)typeof(MainWindow).GetMethod("ReviewDialog", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(main, [review, null])!;
                box.Width = 430;
                box.Height = 340;
                box.Show();
                void Layout() { Dispatcher.UIThread.RunJobs(); box.UpdateLayout(); }
                Layout();
                T[] Shown<T>() where T : Control => box.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();
                bool Fits() => Shown<Button>().All(b => b.TranslatePoint(new Point(b.Bounds.Width, 0), box) is { } end && end.X <= box.Bounds.Width);
                var list = Shown<TextBox>().Single();
                require(list.Text == review.Grown && list.Text.Contains("Example 25") && list.Bounds.Height >= 60 &&
                    Shown<SelectableTextBlock>()[0].Text == review.Headline && Fits(), language + " growing targets");
                require(Shown<Button>().Any(b => SpaceReview.Again.Equals(b.Content)) == review.CanRecompress, language + " recompress offered");
                void Toggle(string name)
                {
                    Shown<Button>().Single(b => name.Equals(b.Content))
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Layout();
                }
                Toggle(SpaceReview.More);
                var filter = Shown<TextBox>().Single(c => !c.IsReadOnly);
                var rows = Shown<TextBox>().Single(c => c.IsReadOnly);
                require(rows.Bounds.Height >= 50 && filter.Bounds.Height > 0 && rows.Text == review.Full() && Fits(), language + " details");
                filter.Text = "Example 23";
                Layout();
                require(rows.Text == review.Details(filter.Text) && !rows.Text!.Contains("Example 1"), language + " filter");
                filter.Text = "";
                Layout();
                require(rows.Text == review.Full(), language + " clear filter");
                Toggle(SpaceReview.Less);
                require(Shown<TextBox>().Single() == list, language + " short view again");
                box.Close();
            }
            main.Close();
        }
    }
}
