#if UNIX_TESTS
using System.Reflection;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RomRedux;

static class NativeWindowChecks
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    public static void Run(string root, string pictures, bool liveIdle)
    {
        Memory.SharedFolder = Path.Combine(root, "profile");
        Unix.Journal.TestFolder = Path.Combine(root, "journal");
        Memory memory = Memory.Load();
        memory.Theme = Path.GetFileName(root);
        memory.Language = "tr";
        if (!memory.Save()) throw new IOException("test profile");
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        // CPU emulation can spend minutes compiling Skia and Avalonia on first use.
        // Only the overall test watchdog changes. All file-use retry deadlines stay fixed.
        bool emulated = Environment.GetEnvironmentVariable("RR_EMULATED_TESTS") == "1";
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(emulated ? 600 : 75));
        Exception? error = null;
        bool passed = false;
        Dispatcher.UIThread.Post(async () =>
        {
            try { await Exercise(root, pictures, memory.Theme, liveIdle); passed = true; }
            catch (Exception ex) { error = ex; }
            finally { stop.Cancel(); }
        });
        Dispatcher.UIThread.MainLoop(stop.Token);
        if (error != null) throw new InvalidOperationException("Native window", error);
        if (!passed) throw new TimeoutException("native window");
    }

    static async Task Exercise(string root, string pictures, string theme, bool liveIdle)
    {
        int count = 0;
        string profile = Path.Combine(Memory.SharedFolder!, "memory.json");
        var window = new MainWindow(profile) { Width = 960, Height = 650 };
        T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, Members)!.GetValue(window)!;
        object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, Members)!.Invoke(window, args);
        string Metric(string name) => Field<TextBlock>(name).Text ?? "";
        void Check(bool success, string label)
        {
            if (!success) throw new InvalidOperationException(label);
            count++;
            Console.WriteLine($"PASS {label}");
        }
        async Task View(string title, Window? dialog = null)
        {
            await Task.Delay(150);
            var view = dialog ?? window;
            view.UpdateLayout();
            var size = new PixelSize((int)view.ClientSize.Width, (int)view.ClientSize.Height);
            using var picture = new RenderTargetBitmap(size);
            picture.Render(view);
            picture.Save(Path.Combine(pictures, title + ".png"), new PngBitmapEncoderOptions());
            Console.WriteLine($"VIEW {title} {size} {Metric("selectedCount")} {Metric("totalSize")} {Metric("estimatedGain")}");
        }

        string[] paths = ["Oyunlar", "Belgeler", "Arşiv"];
        paths = paths.Select(n => Directory.CreateDirectory(Path.Combine(root, n)).FullName).ToArray();
        string[] files = paths.Select(p => Path.Combine(p, "sample.bin")).ToArray();
        int[] mib = [6, 4, 1];
        for (int i = 0; i < files.Length; i++)
        {
            byte[] data = new byte[mib[i] << 20];
            for (int j = 0; j < data.Length; j++) data[j] = (byte)(65 + j % 19);
            if (i == 1 && OperatingSystem.IsLinux())
            {
                new Random(575).NextBytes(data.AsSpan(0, 8192));
                for (int j = 8192; j < data.Length; j += 8192) Buffer.BlockCopy(data, 0, data, j, 8192);
            }
            using (var stream = new FileStream(files[i], FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(true);
            }
            File.SetLastWriteTimeUtc(files[i], DateTime.UtcNow.AddDays(-1));
        }
        (string, DateTime)[] Facts() => files.Select(f =>
            (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), File.GetLastWriteTimeUtc(f))).ToArray();
        var before = Facts();
        bool Packed(int index) => Native.Probe(files[index], mib[index] << 20).Compressed;
        window.Show();
        await View("01-start");
        Check(window.ActualThemeVariant == (theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light), "theme");
        Check(Updater.CurrentText == "0.7.10", "version");
        Field<TabControl>("tabs").SelectedIndex = 4;
        await View("01-settings");
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Lisanslar")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        while (!window.OwnedWindows.Any()) await Task.Delay(50);
        var notices = window.OwnedWindows.Single();
        await View("01-licences", notices);
        var terms = (TextBox)notices.Content!;
        Check(notices.Title == "Lisanslar" && terms.IsReadOnly && terms.IsEffectivelyVisible &&
            terms.Text == Updater.Notices() && terms.Text.Contains("Avalonia") && terms.Text.Contains("SIL OPEN FONT LICENSE"),
            "licence window shows the embedded notices");
        notices.Close();
        await Task.Delay(100);
        Check(!window.OwnedWindows.Any(), "licence window closed");
        Field<TabControl>("tabs").SelectedIndex = 0;
        await Task.Delay(100);
        Check(Field<Control>("welcome").IsEffectivelyVisible && !Field<Control>("selectionBar").IsVisible, "empty state");
        Check(window.GetVisualDescendants().OfType<Button>().Count(b => b.IsEffectivelyVisible && b.IsEnabled &&
            (b.Content as string is "Klasör ekle" or "Dosya ekle")) == 2, "two add actions");
        var demonstration = FeatureChecks.Progress();
        demonstration.Work.Start();
        await (Task)Call("AddTargets", paths, true)!;
        var rows = Field<Table>("targets");
        Check(rows.Rows.Count == 3 && Metric("totalSize") == Fmt.Bytes(11L << 20), "measured all");
        Check(Facts().SequenceEqual(before), "preview content and times");
        rows.Rows[2].Checked = false;
        rows.List.SelectedIndex = 2;
        await View("02-selected");
        var picker = Field<MethodList>("algorithm");
        Check(picker.SelectedIndex == -1 && Metric("estimatedGain") == L.T("Yöntem seç"), "no method marked at the start");
        picker.SelectedIndex = 0;
        string estimate = Metric("estimatedGain");
        Check(Metric("selectedCount") == "2 / 3" && Metric("totalSize") == Fmt.Bytes(10L << 20) &&
            estimate.StartsWith("≈ ") && estimate != "≈ 0 B", "only checked folders counted");
        Check(picker.ItemCount == GainEstimates.Methods.Length, "native algorithm list");
        if (OperatingSystem.IsLinux())
        {
            picker.SelectedIndex = 2;
            Check(Metric("estimatedGain") != estimate && Metric("totalSize") == Fmt.Bytes(10L << 20) &&
                Memory.Load(profile).Algorithm == nameof(Algorithm.Lzo), "LZO estimate updates with no change of selection");
            picker.SelectedIndex = 0;
            Check(Metric("estimatedGain") == estimate && Facts().SequenceEqual(before), "Zstd estimate restored, files unchanged");
        }
        window.Width = 860;
        window.Height = 580;
        await View("03-compact");
        foreach (string key in new[] { "selectedCount", "totalSize", "estimatedGain", "compress", "decompress", "measure" })
        {
            var c = Field<Control>(key);
            var position = c.TranslatePoint(default, window)!.Value;
            Check(c.IsEffectivelyVisible && position.X >= 0 && position.Y >= 0 &&
                position.X + c.Bounds.Width <= window.ClientSize.Width + 1 &&
                position.Y + c.Bounds.Height <= window.ClientSize.Height + 1, $"compact: {key}");
        }
        var diskName = Field<DiskPanel>("disks").Children[0].GetVisualDescendants().OfType<TextBlock>().First().Text;
        Check(OperatingSystem.IsLinux() ? diskName?.StartsWith(Native.VolumeOf(root)) == true : diskName == L.T("Ana disk"),
            "checked volume displayed first");
        foreach (var row in rows.Rows) row.Checked = false;
        Check(Metric("totalSize") == "–" && !Field<Button>("compress").IsEnabled, "empty selection");
        rows.Rows[0].Checked = rows.Rows[1].Checked = true;
        await (Task)Call("Start", "measure")!;
        Check(Metric("totalSize") == Fmt.Bytes(10L << 20), "measure selected");
        var auto = Field<CheckBox>("autoMeasure");
        Check(auto.IsChecked == false && Memory.Load(profile).LastReadings().Count() == 3,
            "default manual with saved measurements");
        Check(Field<string>("recentCheck").Length > 0 && Metric("readingNote") == Field<string>("recentCheck"),
            "verified cache visible");
        auto.IsChecked = true;
        Check(Memory.Load(profile).MeasureOnStartup, "startup preference saved");
        await (Task)Call("MeasureAtStartup")!;
        Check(Field<string>("recentCheck").Length > 0 && Facts().SequenceEqual(before), "automatic measurement preserves samples");
        auto.IsChecked = false;
        Check(!Memory.Load(profile).MeasureOnStartup, "automatic measurement can be turned off");
        var delay = TimeSpan.FromSeconds(2.1) - demonstration.Work.Elapsed;
        if (delay > TimeSpan.Zero) await Task.Delay(delay);
        var engineField = typeof(MainWindow).GetField("engine", Members)!;
        var measuringField = typeof(MainWindow).GetField("measuring", Members)!;
        measuringField.SetValue(window, true);
        Call("SetBusy", true);
        Check(auto.IsEnabled && picker.IsEnabled && Field<CheckBox>("idleOption").IsEnabled, "settings stay open during a measurement");
        Call("SetBusy", false);
        engineField.SetValue(window, demonstration);
        Call("SetBusy", true);
        Call("OnTick", window, EventArgs.Empty);
        await View("11-progress");
        Check(Field<ProgressBar>("progress").Value == 600 && Metric("progressText").Contains("kalan") &&
            Metric("currentFile") == demonstration.CurrentFile && !auto.IsEnabled, "progress speed, ETA and current file");
        demonstration.Work.Stop();
        engineField.SetValue(window, null);
        Call("SetBusy", false);
        window.Width = 1040;
        window.Height = 690;
        var started = (Task)Call("Start", "compress")!;
        Check(!started.IsCompleted && window.OwnedWindows.Count == 1, "two targets are confirmed first");
        window.OwnedWindows[0].Close(true);
        await started;
        await View("04-compressed");
        Check(Packed(0) && Packed(1) && !Packed(2), "only checked files compressed");
        Check(Facts().SequenceEqual(before), "compressed content and times");
        Check(Metric("estimatedGain") == "≈ 0 B", "updated estimate");
        Check(Memory.Load(profile).History.Count == 2, "two history entries");
        Check(Memory.Load(profile).History.All(h => h.TargetKey != null && h.TargetKey == Native.TargetKey(h.Path)),
            "history bound to both real targets");
        byte[] historyBeforeReview = File.ReadAllBytes(profile);
        Field<TabControl>("tabs").SelectedIndex = 2;
        string standing = Metric("historySummary");
        var inspect = (Task)Call("ReviewLoose", true, null!)!;
        Check(inspect.IsCompleted || Field<Button>("stopReview").IsVisible, "a review can be stopped where it was started");
        while (!inspect.IsCompleted && !window.OwnedWindows.Any()) await Task.Delay(50);
        if (inspect.IsCompleted) await inspect;
        var dialog = window.OwnedWindows.Single();
        Check(dialog.Title == SpaceReview.Title, "space review opens without a write confirmation");
        await View("12-space", dialog);
        string headline = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().First(t => t.IsEffectivelyVisible).Text!;
        Check(headline.Length > 0 && Field<TextBox>("result").Text!.StartsWith(headline), "the answer comes first and stays in the result");
        dialog.GetVisualDescendants().OfType<Button>().Single(b => SpaceReview.More.Equals(b.Content))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        var fields = dialog.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible).ToArray();
        var full = fields.Single(t => t.IsReadOnly).Text!;
        Check(full.Contains(L.F("Dosya sayısı  {0:N0} → {1:N0}", 2, 2)) &&
            full.Contains(L.T("Disk tasarrufundaki değişim")) == Native.PerFileSizes, "aggregates match storage capabilities");
        fields.Single(t => !t.IsReadOnly).Text = "Belgeler";
        await View("13-filter", dialog);
        var found = fields.Single(t => t.IsReadOnly).Text!;
        Check(found.Contains(paths[1]) && !found.Contains(paths[0]) && !found.Contains(files[1]),
            "filter only shows the matching target");
        dialog.Close();
        await inspect;
        var again = (Task)Call("OpenReview")!;
        await Task.Delay(100);
        var kept = window.OwnedWindows.Single();
        Check(!Field<Button>("stopReview").IsVisible && kept.GetVisualDescendants().OfType<SelectableTextBlock>().First(t => t.IsEffectivelyVisible).Text == headline &&
            kept.GetVisualDescendants().OfType<Button>().Any(b => LastReview.ScanAll.Equals(b.Content) && b.IsEffectivelyVisible), "the last answer opens without a scan");
        await View("13-kept", kept);
        kept.Close();
        await again;
        Check(Field<TabControl>("tabs").SelectedIndex == 2 && Metric("historySummary") == standing &&
            !Field<Button>("stopReview").IsVisible, "the review stays in the history tab");
        Field<TabControl>("tabs").SelectedIndex = 0;
        Check(Facts().SequenceEqual(before) && Packed(0) && Packed(1) && !Packed(2) &&
            File.ReadAllBytes(profile).SequenceEqual(historyBeforeReview), "read-only review leaves files, compression and history intact");
        async Task Answer(bool confirm)
        {
            Task ask = (Task)Call("Decompress", (object)paths.Take(2).ToList())!;
            await Task.Delay(130);
            var prompt = window.OwnedWindows.Single();
            prompt.Close(confirm);
            await ask;
        }
        await Answer(false);
        Check(Packed(0) && Packed(1) && Memory.Load(profile).History.Count == 2, "cancel restore");
        await Answer(true);
        await View("05-restored");
        Check(!Packed(0) && !Packed(1) && !Packed(2), "plain files after restore");
        Check(Facts().SequenceEqual(before), "restored content and times");
        Check(Metric("estimatedGain") == estimate, "estimate after restore");
        Check(Memory.Load(profile).History.Count == 4, "restored history");
        var savedHistory = Field<Memory>("memory").History;
        Field<Memory>("memory").History = FeatureChecks.History();
        Call("FillHistory");
        Field<TabControl>("tabs").SelectedIndex = 2;
        Field<ComboBox>("chartPeriod").SelectedIndex = 0;
        var records = Field<TreeView>("history");
        var menu = records.ContextMenu!;
        records.SelectedItem = null;
        // Asked for as a right click does; Open alone would skip the menu's own refusal.
        records.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs());
        Check(!menu.IsOpen, "no history menu without a record");
        records.SelectedItem = records.Items[0];
        records.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs());
        Check(menu.IsOpen && menu.Items.Count == 1 && menu.Items[0] is MenuItem { IsEnabled: true } undo &&
            Equals(undo.Header, L.T("Seçileni geri aç")), "history menu decompresses the record");
        menu.Close();
        var chart = Field<SavingsChart>("chart");
        await View("09-savings");
        Check(chart.IsEffectivelyVisible && chart.Data.Points.Length == 7 && chart.Data.Value(6) == (1528L << 20) &&
            Metric("chartCaption") == chart.Data.Caption, "7-day total graph");
        Field<ComboBox>("chartMode").SelectedIndex = 1;
        chart.Data.Select(5);
        chart.RefreshCaption();
        await View("10-changes");
        Check(chart.Data.Bars && chart.Data.Value(5) == -(103L << 20) && Metric("chartCaption") == chart.Data.Caption,
            "negative history change and caption");
        Field<Memory>("memory").History = savedHistory;
        Call("FillHistory");
        Check(chart.Data.Focus < 0 && Memory.Load(profile).History.Count == 4, "chart refresh leaves history on disk alone");
        Field<TabControl>("tabs").SelectedIndex = 0;
        await (Task)Call("AddTargets", new string[] { files[0] }, true)!;
        await View("06-nested");
        Check(Metric("selectedCount") == "3 / 4" && Metric("totalSize") == Fmt.Bytes(10L << 20), "nested totals");
        rows.Rows[0].Checked = false;
        Check(Metric("totalSize") == Fmt.Bytes(10L << 20), "nested child after unchecking parent");
        Check(!Directory.EnumerateFiles(root, ".romredux~*.tmp", SearchOption.AllDirectories).Any(), "no leftovers");
        window.Close();
        window = new MainWindow(profile);
        window.Show();
        await Task.Delay(130);
        rows = Field<Table>("targets");
        Check(rows.Rows.Count == 4, "restored target list");
        await (Task)Call("Start", "measure")!;
        Check(Metric("totalSize") == Fmt.Bytes(11L << 20), "nested total after reopening");
        rows.List.SelectAll();
        Call("RemoveSelected");
        await Task.Delay(100);
        Check(Field<Control>("welcome").IsEffectivelyVisible && rows.Rows.Count == 0, "back to first use");
        // Use the fixture's own profile for the failure, retry and stale-window checks.
        var model = Field<Memory>("memory");
        model.Suggestions.Add(new Suggestion { Path = paths[0], Logical = 6L << 20, Compressible = 6L << 20 });
        Call("FillSuggestions");
        Field<Table>("suggestions").Rows.Single().Checked = true;
        try
        {
            Memory.HandBack = name =>
            {
                if (name.StartsWith(profile + ".", StringComparison.Ordinal) &&
                    !name.Contains(".protection.json.", StringComparison.Ordinal) &&
                    name.EndsWith(".tmp", StringComparison.Ordinal)) throw new UnauthorizedAccessException();
            };
            await (Task)Call("ProtectSuggested")!;
        }
        finally { Memory.HandBack = null; }
        window.Width = 860;
        window.Height = 580;
        await View("07-retry");
        Check(!model.CanProcess && model.SaveFailed && Metric("scanStatus") == model.Warning &&
            Field<Button>("protectionAction").IsEffectivelyVisible && Memory.Load(profile).NeedsReview,
            "save failure is visible and blocks a second session");
        await (Task)Call("ReviewProtection")!;
        Check(model.CanProcess && !Field<Control>("protectionStrip").IsVisible &&
            Memory.Load(profile).Excluded.SequenceEqual([paths[0]]), "retry persists exclusion");
        var other = Memory.Load(profile);
        other.Excluded.Add(paths[1]);
        Check(other.Save(), "another session persists exclusion");
        await (Task)Call("RunAsync", "compress", new string[] { paths[1] })!;
        Check(model.IsStale && Field<Control>("protectionStrip").IsVisible &&
            !Field<Button>("protectionAction").IsVisible && !Packed(1) &&
            Memory.Load(profile).Excluded.Count == 2, "stale window cannot operate or overwrite");
        window.Close();

        File.WriteAllText(profile, "{");
        window = new MainWindow(profile) { Width = 860, Height = 580 };
        window.Show();
        await View("08-review");
        model = Field<Memory>("memory");
        var action = Field<Button>("protectionAction");
        var point = action.TranslatePoint(default, window)!.Value;
        Check(model.NeedsReview && model.Excluded.Count == 2 && Field<TabControl>("tabs").SelectedIndex == 3 &&
            action.IsEffectivelyVisible && point.X >= 0 && point.Y >= 0 &&
            point.X + action.Bounds.Width <= window.ClientSize.Width + 1 &&
            point.Y + action.Bounds.Height <= window.ClientSize.Height + 1, "review action visible in compact window");
        async Task Review(bool confirm)
        {
            Task prompt = (Task)Call("ReviewProtection")!;
            await Task.Delay(130);
            window.OwnedWindows.Single().Close(confirm);
            await prompt;
        }
        await Review(false);
        Check(model.NeedsReview && File.ReadAllText(profile) == "{" && !model.CanProcess, "cancel keeps lockout");
        await Review(true);
        var reloaded = Memory.Load(profile);
        Check(reloaded.CanProcess && reloaded.Excluded.SequenceEqual(paths.Take(2)) &&
            !Field<Control>("protectionStrip").IsVisible && File.ReadAllText(profile + ".bad") == "{",
            "explicit approval restores exclusions and preserves damaged profile");
        Check(Facts().SequenceEqual(before), "file bytes and timestamps after profile recovery");
        window.Close();

        // Use the live OS counter only on an isolated, already idle desktop.
        // Never change the host's session input or the weekly task for a test.
        string idleProfile = Path.Combine(root, "idle", "memory.json");
        var idleMemory = Memory.Load(idleProfile);
        idleMemory.Targets.AddRange(paths);
        idleMemory.Excluded.Add(paths[2]);
        Check(idleMemory.Save(), "isolated suggestion profile");
        window = new MainWindow(idleProfile) { Width = 900, Height = 620 };
        window.Show();
        await (Task)Call("RunAsync", "compress", paths[..2])!;
        Check(Packed(0) && Packed(1) && !Packed(2), "suggestion baseline");
        foreach (var file in files.Take(2))
        {
            string fresh = Path.Combine(root, Guid.NewGuid().ToString("N"));
            using (var stream = new FileStream(fresh, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(File.ReadAllBytes(file));
                stream.Flush(true);
            }
            File.SetLastWriteTimeUtc(fresh, File.GetLastWriteTimeUtc(file));
            File.Move(fresh, file, overwrite: true);
        }
        var quiet = Field<IdleSavings>("idle");
        if (!liveIdle)
        {
            quiet = new IdleSavings(input: () => Task.FromResult<TimeSpan?>(IdleSavings.Quiet));
            typeof(MainWindow).GetField("idle", Members)!.SetValue(window, quiet);
        }
        Field<TabControl>("tabs").SelectedIndex = 2;
        var unchanged = File.ReadAllBytes(idleProfile);
        if (liveIdle)
        {
            Check(await SessionIdle.ReadAsync() >= IdleSavings.Quiet, "OS counter above thirty minutes");
            typeof(MainWindow).GetField("idleReady", Members)!.SetValue(window, true);
            for (int attempt = 0; attempt < 300 && quiet.Offers.Count == 0; attempt++) await Task.Delay(100);
            Check(quiet.Offers.Count == 2, "ordinary timer and live OS counter trigger suggestions");
        }
        else
        {
            typeof(MainWindow).GetField("idleReady", Members)!.SetValue(window, true);
            await (Task)Call("CheckIdleAsync", false)!;
        }
        await View("14-idle");
        Check(Field<TabControl>("tabs").SelectedIndex == 2 && Field<Control>("idleStrip").IsEffectivelyVisible &&
            Field<CheckBox>("idleOption").IsChecked == true && quiet.Offers.Count == 2 &&
            !window.OwnedWindows.Any() && !Packed(0) && !Packed(1), "automatic suggestion without focus or file changes");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var open = (Task)Call("CheckIdleAsync", true)!;
            while (!open.IsCompleted && !window.OwnedWindows.Any()) await Task.Delay(50);
            if (open.IsCompleted) await open;
            var prompt = window.OwnedWindows.Single();
            await Task.Delay(100);
            var rowsIdle = prompt.GetVisualDescendants().OfType<CheckBox>().ToList();
            var apply = prompt.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, L.T("Yeniden sıkıştır")));
            Check(rowsIdle.Count == 2 && rowsIdle.All(c => c.IsChecked != true) && !apply.IsEnabled, "explicit choice required");
            if (attempt == 0)
            {
                prompt.Close();
                await open;
                Check(!Packed(0) && !Packed(1) && File.ReadAllBytes(idleProfile).SequenceEqual(unchanged),
                    "cancelled suggestion leaves files and profile intact");
                continue;
            }
            int chosen = Array.IndexOf(paths, quiet.Offers[0].Path);
            rowsIdle[0].IsChecked = true;
            await View("15-idle-review", prompt);
            Check(apply.IsEnabled && chosen is 0 or 1, "one selected folder");
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await open;
            Check(Packed(chosen) && !Packed(1 - chosen) && !Packed(2) &&
                Memory.Load(idleProfile).History.Count == 3 && Facts().SequenceEqual(before),
                "native approval compresses one target without changing content or times");
            await (Task)Call("CheckIdleAsync", false)!;
            Check(!Field<Control>("idleStrip").IsVisible && quiet.Offers.Count == 0,
                "unselected folders do not trigger immediate reminders after approval");
        }
        window.Close();
        Console.WriteLine($"Native window passed. {count} checks.");
    }
}
#endif
