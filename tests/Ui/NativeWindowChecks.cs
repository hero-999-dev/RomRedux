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
    public static void Run(string root, string pictures)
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
            try { await Exercise(root, pictures, memory.Theme); passed = true; }
            catch (Exception ex) { error = ex; }
            finally { stop.Cancel(); }
        });
        Dispatcher.UIThread.MainLoop(stop.Token);
        if (error != null) throw new InvalidOperationException("Native window", error);
        if (!passed) throw new TimeoutException("native window");
    }

    static async Task Exercise(string root, string pictures, string theme)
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
        Check(Updater.CurrentText == "0.6.2", "version");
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
        string estimate = Metric("estimatedGain");
        Check(Metric("selectedCount") == "2 / 3" && Metric("totalSize") == Fmt.Bytes(10L << 20) &&
            estimate.StartsWith("≈ ") && estimate != "≈ 0 B", "only checked folders counted");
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
        Check(auto.IsEffectivelyVisible && auto.IsChecked == false && Memory.Load(profile).LastReadings().Count() == 3,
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
        await (Task)Call("Start", "compress")!;
        await View("04-compressed");
        Check(Packed(0) && Packed(1) && !Packed(2), "only checked files compressed");
        Check(Facts().SequenceEqual(before), "compressed content and times");
        Check(Metric("estimatedGain") == "≈ 0 B", "updated estimate");
        Check(Memory.Load(profile).History.Count == 2, "two history entries");
        byte[] historyBeforeReview = File.ReadAllBytes(profile);
        var inspect = (Task)Call("RecompressLoose", true)!;
        while (!inspect.IsCompleted && !window.OwnedWindows.Any()) await Task.Delay(50);
        if (inspect.IsCompleted) await inspect;
        var dialog = window.OwnedWindows.Single();
        Check(dialog.Title == SpaceReview.Title, "space review opens without a write confirmation");
        await View("12-space", dialog);
        var summary = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.IsEffectivelyVisible && t.IsReadOnly);
        Check(summary.Text!.Contains(L.F("Dosya sayısı  {0:N0} → {1:N0}", 2, 2)) &&
            !summary.Text.Contains(paths[0]) &&
            Field<TextBox>("result").Text!.Contains(L.T("Diskteki değişim")) == Native.PerFileSizes,
            "aggregates match storage capabilities");
        dialog.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
        await Task.Delay(100);
        var fields = dialog.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible).ToArray();
        fields.Single(t => !t.IsReadOnly).Text = "Belgeler";
        await View("13-filter", dialog);
        var found = fields.Single(t => t.IsReadOnly).Text!;
        Check(found.Contains(paths[1]) && !found.Contains(paths[0]) && !found.Contains(files[1]),
            "filter only shows the matching target");
        dialog.Close();
        await inspect;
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
        Console.WriteLine($"Native window passed. {count} checks.");
    }
}
#endif
