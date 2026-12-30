using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RomRedux;

#if UNIX_TESTS && !MAC_TESTS
if (args is ["--idle-desktop"])
{
    IdleDesktopChecks.Run().GetAwaiter().GetResult();
    return;
}
#endif

if (args is ["--mac-idle-policy"])
{
    IdleChecks.MacPolicy();
    ReleaseChecks.ManagedMac();
    return;
}

if (args is ["--release-checks", var releaseFolder])
{
    ReleaseChecks.Run(releaseFolder);
    return;
}

if (args is ["--idle-savings", var idleFolder])
{
    IdleChecks.Run(idleFolder);
    return;
}

if (args is ["--space-review", var reviewFolder])
{
    SpaceChecks.Run(reviewFolder);
    return;
}

if (args is ["--features", var features])
{
    FeatureChecks.Run(features);
    return;
}

if (args is ["--interrupt-install", var file, var area, var nonce])
{
    PackageChecks.Interrupt(file, area, nonce);
    return;
}

if (args is ["--update-test", var archive, var install, ..])
{
    PackageChecks.Run(archive, install, args.ElementAtOrDefault(3));
    return;
}

#if MAC_TESTS
if (args is ["--mac-late-readers", var macFolder])
{
    if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Run the exchange tests on macOS.");
    MacSwapChecks.Run(macFolder);
    return;
}
#endif

#if UNIX_TESTS
if (args is ["--retention", _] or ["--retention", _, "--compsize"])
{
    RetentionChecks.Run(args[1], args.Length == 3);
    return;
}
if (args is ["--exchange", var exchangeFolder])
{
    ExchangeChecks.Run(exchangeFolder);
    return;
}
if (args is ["--low-space", var disk])
{
    SafetyChecks.LowSpace(disk);
    return;
}
if (args is ["--recovery", var phase, var sandbox])
{
    RecoveryChecks.Run(phase, sandbox);
    return;
}
if (args is ["--native" or "--native-live-idle", var data, var pictures])
{
    NativeWindowChecks.Run(data, pictures, args[0] == "--native-live-idle");
    return;
}
if (args is ["--safety", var files])
{
    SafetyChecks.Paths(files);
    return;
}
if (args.Length == 2 && args[0].EndsWith("-file-use", StringComparison.Ordinal))
    Unix.Journal.TestFolder = Path.Combine(args[1], "file-use-journal");
#endif

if (args is ["--mac-file-use", var parentFolder])
{
    if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("The file-use tests require macOS and APFS.");
    UnixFileUse.Run(parentFolder);
    return;
}

#if UNIX_TESTS && !MAC_TESTS
if (args is ["--zstd-level", var levelFolder])
{
    LevelChecks.Run(levelFolder);
    return;
}
#endif

if (args is ["--linux-file-use", var linuxFolder])
{
    if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("The file-use tests require Linux and Btrfs.");
    UnixFileUse.Run(linuxFolder);
    return;
}

// Run the real compact Fluent theme, fonts and Skia layout without opening a desktop window.
// An isolated memory keeps the app's targets, update check and recovery journal out of these tests.
string folder = Directory.CreateTempSubdirectory("romredux-ui-").FullName;
Memory.SharedFolder = folder;
try
{
    var m = Memory.Load();
    SafetyChecks.Space();
    // Not a full path on any system, so none of them is looked for and found missing.
    string example = OperatingSystem.IsWindows() ? "/example" : "example";
    m.Targets = Enumerable.Range(1, 24).Select(n => $"{example}/Games & Tools/{new string('a', 100)}/{n}.bin").ToList();
    m.Excluded.Add(m.Targets[0]);
    m.Suggestions.Add(new Suggestion
    {
        Path = folder, Logical = 620L << 30, OnDisk = 600L << 30, RecentBytes = 480L << 30,
        Compressible = 390L << 30, EstimatedGain = 225L << 30,
    });
    m.History = FeatureChecks.History();
    m.ScanDate = new DateTime(2026, 12, 17, 15, 30, 0);
    if (!m.Save()) throw new IOException("Unable to create the test memory.");

    AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont().SetupWithoutStarting();
    // Sum unrounded bytes. A checked parent covers the child, but not a sibling with a similar name.
    string parent = Path.Combine(folder, "Games"), child = Path.Combine(parent, "One"), sibling = parent + "2";
    var preview = new SelectionPreview();
    preview.Remember(new Suggestion { Path = parent, Logical = 4000, EstimatedGain = 1500 });
    preview.Remember(new Suggestion { Path = child, Logical = 2000, EstimatedGain = 1200 });
    preview.Remember(new Suggestion { Path = sibling, Logical = 1000, EstimatedGain = 300 });
    var roots = SelectionPreview.Roots([child, sibling, parent, parent + Path.DirectorySeparatorChar]);
    var full = preview.Summary([parent, sibling, child], 3, false);
    if (roots.Count != 2 || roots.Contains(child) || !roots.Contains(sibling) ||
        full.Size != Fmt.Bytes(5000) || full.Gain != $"≈ {Fmt.Bytes(1800)}" ||
        !SelectionPreview.Overlap(parent, child) || SelectionPreview.Overlap(parent, sibling))
        throw new InvalidOperationException("Nested targets counted twice or sibling missing.");
    if (preview.Summary([child], 3, false).Size != Fmt.Bytes(2000)) throw new InvalidOperationException("Lost child");
    preview.StartMeasurement([child]);
    if (!preview.IncludesHistory([parent]) || preview.IncludesHistory([sibling]))
        throw new InvalidOperationException("Rechecking a child left a stale parent or invalidated a sibling.");
    if (preview.Summary([child, sibling], 3, false).Size == Fmt.Bytes(1000)) throw new InvalidOperationException("Partial total");
    preview.Remember(new TargetResult { Path = sibling, Logical = 1000, DiskAfter = 500 }, "compress", false);
    if (preview.Summary([sibling], 1, false).Gain != $"≈ {Fmt.Bytes(0)}") throw new InvalidOperationException("Past saving counted again");
    preview.Remember(new TargetResult { Path = sibling, Logical = 1000, DiskAfter = 500 }, "compress", true);
    if (preview.Summary([sibling], 1, false).Gain != L.T("Ölç ile güncelle")) throw new InvalidOperationException("Stopped run shown as complete");
    // A deleted target was looked at: it is left out and named, and the others keep their totals.
    string goneTarget = Path.Combine(folder, "Gone");
    preview.Remember(new TargetResult { Path = goneTarget, Unavailable = true }, "measure", false);
    var kept = new TargetResult { Path = sibling, Logical = 1000, DiskAfter = 1000 };
    kept.Estimate(GainEstimates.From([400, 300, 200, 100]));
    preview.Remember(kept, "measure", false);
    if (preview.LeftOutNote([sibling]) != null || preview.LeftOutNote([goneTarget, sibling]) == null ||
        preview.Summary([goneTarget, sibling], 2, false).Gain != $"≈ {Fmt.Bytes(400)}" ||
        GainEstimates.Methods.ToArray().Any(m => !preview.Estimate([goneTarget, sibling], false, m).Saving.StartsWith('≈')) ||
        preview.Summary([goneTarget], 1, false).Gain != "–" || preview.Estimate([goneTarget], false, preview.Method).Size != "–" ||
        preview.Estimate([goneTarget, sibling, child], false, preview.Method).Size != "–")
        throw new InvalidOperationException("An unreadable target hid the totals, or an unmeasured one did not.");
    // It is compressed with the others all the same, so the question may not pass their total off as everything.
    if (preview.CompressQuestion([goneTarget, sibling]) != L.F("{0:N0} hedef {1} yöntemiyle sıkıştırılacak.\n\n{4:N0} hedef tam ölçülemedi: aşağıdaki sayılara katılmadı, ama yine de işlenecek.\n\nDiğerlerinin toplam boyutu {2}, tahmini kazancı {3}.\n\nDevam edilsin mi?",
            2, preview.Method.ToString().ToUpperInvariant(), Fmt.Bytes(1000), $"≈ {Fmt.Bytes(400)}", 1))
        throw new InvalidOperationException("The question hides a target that could not be measured: " + preview.CompressQuestion([goneTarget, sibling]));
    // The line that accounts for the drive uses the space on the disk, never the size before compression.
    long mib = 1 << 20;
    void Measured(long logical, long disk)
    {
        var result = new TargetResult { Path = sibling, Logical = logical, DiskAfter = disk };
        result.Estimate(GainEstimates.From([4, 3, 2, 1]));
        preview.Remember(result, "measure", false);
    }
    Measured(long.MaxValue / 4, mib);
    preview.Remember(new Suggestion { Path = parent, Logical = 4 * mib, OnDisk = 2 * mib, EstimatedGain = 0 });
    string share = preview.DiskShare([sibling, parent], []);
    if (preview.DiskText([sibling, parent, goneTarget]) != Fmt.Bytes(3 * mib) || !share.Contains(Fmt.Bytes(3 * mib)) || share.Contains('\n') ||
        preview.DiskShare([sibling, child], []) != "" || preview.DiskText([sibling, child]) != "–" || preview.DiskShare([], []) != "" ||
        preview.DiskShare([sibling], [Path.Combine(folder, "Never read")]) == preview.DiskShare([sibling], []))
        throw new InvalidOperationException("Disk share is not the space on the disk, or shown while something is unmeasured: " + preview.DiskText([sibling, parent, goneTarget]) + " | " + share);
    // The estimate stands beside the real saving: only for measured targets, never after a stopped run.
    Measured(4 * mib, 4 * mib);
    var promised = preview.Expected([sibling, goneTarget], GainEstimates.Methods[0]);
    HistoryEntry Ran(long? estimate, long saved, bool stopped = false) =>
        new() { Action = "compress", Before = 4 * mib, After = 4 * mib - saved, Estimated = estimate, Cancelled = stopped };
    string? One(params HistoryEntry[] run) => SelectionPreview.EstimateNote(run);
    if (promised.Count != 1 || promised[sibling] != GainEstimates.From([4, 3, 2, 1])!.For(GainEstimates.Methods[0]) ||
        One(Ran(2 * mib, mib)) != L.F("Tahmini kazanç ≈ {0} · gerçek kazanç {1}", Fmt.Bytes(2 * mib), Fmt.Bytes(mib)) ||
        One(Ran(2 * mib, mib), Ran(null, 3 * mib)) != L.F("Tahmini kazanç ≈ {0} · gerçek kazanç {1} (önceden ölçülen {2:N0} hedefte)", Fmt.Bytes(2 * mib), Fmt.Bytes(mib), 1) ||
        One(Ran(null, mib)) != null || One(Ran(2 * mib, mib, true)) != null || One() != null)
        throw new InvalidOperationException("The estimate beside the real saving is wrong: " + One(Ran(2 * mib, mib)));
    preview.Remember(new TargetResult { Path = sibling, Logical = 4 * mib, DiskAfter = mib }, "compress", false);
    if (preview.Expected([sibling], GainEstimates.Methods[0]).Count != 0) throw new InvalidOperationException("A finished run was taken for an estimate.");
    Measured(1, long.MaxValue / 4);
    if (preview.DiskShare([sibling], []) != "") throw new InvalidOperationException("A share that does not add up was shown.");
    preview.Remember(kept, "measure", false);
    preview.Forget(goneTarget);
    // A target that is not there is told apart, leaves the counts and comes back with its folder.
    var looked = SelectionPreview.FindMissing([goneTarget, folder, @"\\server\share\gone"]);
    if (!looked.SequenceEqual([goneTarget]) || !preview.SetMissing([goneTarget, folder], looked).SequenceEqual([goneTarget]) ||
        !preview.IsMissing(goneTarget) || preview.IsMissing(folder) || preview.SetMissing([goneTarget, folder], looked).Count != 0 ||
        preview.Summary([folder], 2, false).Count != "1 / 1" || preview.MissingNote == null ||
        !preview.SetMissing([goneTarget], []).SequenceEqual([goneTarget]) || preview.Summary([folder, goneTarget], 2, false).Count != "2 / 2")
        throw new InvalidOperationException("A target that is gone was not told apart, or did not come back.");
    preview.SetMissing([goneTarget], [goneTarget]);
    preview.Drop(goneTarget);
    if (preview.Missing != 0) throw new InvalidOperationException("A removed target is still counted as missing.");
    int views = 0;
    foreach (var (language, _) in L.Languages)
    {
        Environment.SetEnvironmentVariable("ROMREDUX_LANG", language);
        var empty = new MainWindow(Path.Combine(folder, "empty.json")) { Width = 860, Height = 580 };
        empty.Show();
        Dispatcher.UIThread.RunJobs();
        empty.UpdateLayout();
        var first = empty.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToArray();
        if (first.Any(c => c is Table or ProgressBar or TextBox) || first.OfType<ComboBox>().Any() ||
            !first.OfType<Button>().Any(b => Equals(b.Content, L.T("Bilgisayarı tara")) && b.IsEnabled) ||
            !first.OfType<Button>().Any(b => Equals(b.Content, L.T("Klasör ekle")) && b.IsEnabled) ||
            !first.OfType<Button>().Any(b => Equals(b.Content, L.T("Dosya ekle")) && b.IsEnabled) ||
            first.OfType<Button>().Any(b => Equals(b.Content, L.T("Ölç")) || Equals(b.Content, L.T("Sıkıştır"))))
            throw new InvalidOperationException($"{language}: wrong first-use actions");
        TourChecks.Run(empty, language);
        empty.Close();
        var window = new MainWindow(Path.Combine(folder, "memory.json"));
        T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        void Call(string name, params object[] values) =>
            typeof(MainWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, values);
        window.Show();
        Field<DispatcherTimer>("tick").Stop();
        var tabs = Field<TabControl>("tabs");
        var targets = Field<Table>("targets");
        var count = Field<TextBlock>("selectedCount");
        var size = Field<TextBlock>("totalSize");
        var gain = Field<TextBlock>("estimatedGain");
        if (Field<MethodList>("algorithm").SelectedIndex != -1) throw new InvalidOperationException($"{language}: a method is marked at the start");
        Field<MethodList>("algorithm").SelectedIndex = 0;
        foreach (var row in targets.Rows)
            Call("ShowRow", new TargetResult { Path = (string)row.Tag, Files = 4, Logical = 32L << 30,
                DiskAfter = 23L << 30, EstimatedGain = 5L << 30 }, "measure", false);
        Call("RefreshSelection");
        targets.List.SelectedIndex = 0;
        if (count.Text != "24 / 24" || size.Text != Fmt.Bytes(768L << 30) || gain.Text != $"≈ {Fmt.Bytes(120L << 30)}")
            throw new InvalidOperationException($"{language}: checked and highlighted rows confused");
        foreach (var row in targets.Rows) row.Checked = false;
        if (count.Text != "0 / 24" || size.Text != "–" || gain.Text != "–" || Field<Button>("compress").IsEnabled)
            throw new InvalidOperationException($"{language}: stale empty selection");
        targets.Rows[1].Checked = true;
        if (size.Text != Fmt.Bytes(32L << 30) || gain.Text != $"≈ {Fmt.Bytes(5L << 30)}" || !Field<Button>("compress").IsEnabled)
            throw new InvalidOperationException($"{language}: checked row was not included");
        targets.Rows[0].Checked = true;
        Call("SetBusy", true);
        if (Field<CheckBox>("autoMeasure").IsEnabled || Field<Button>("compress").IsVisible || !Field<Button>("stop").IsVisible ||
            targets.Rows[0].View.Children.OfType<CheckBox>().Single().IsEnabled)
            throw new InvalidOperationException($"{language}: busy selection");
        Call("SetBusy", false);
        Field<TextBox>("result").Text = "Output";
        var disks = Field<DiskPanel>("disks");
        disks.Children.Clear();
        for (int i = 0; i < 8; i++) disks.Children.Add(new Border { Height = DiskPanel.RowHeight });
        Field<TextBlock>("currentFile").Text = m.Targets[0];
        Field<TextBlock>("checkNote").Text = L.F("GitHub şimdilik yeni soru kabul etmiyor; {0} sonra yeniden dene.", "17.12.2026 23:12");
        Field<TextBlock>("updateText").Text = L.F("Yeni sürüm var: RomRedux {0} (bu kopya {1}).", "1.2.3", "1.2.2");
        Field<WrapPanel>("updateStrip").IsVisible = true;
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            Application.Current!.RequestedThemeVariant = theme;
            foreach (var (width, height) in new[] { (1040, 700), (860, 580), (1280, 760) })
            {
                window.Width = width;
                window.Height = height;
                for (int index = 0; index < 5; index++)
                {
                    tabs.SelectedIndex = index;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    string context = $"{Platform.System} {language} {theme} {width}x{height} tab {index}";
                    void Require(bool ok, string detail)
                    {
                        if (!ok) throw new InvalidOperationException($"{context}: {detail}");
                    }
                    Require(window.ClientSize == new Size(width, height), $"unexpected viewport {window.ClientSize}");
                    Require((Look.Gray.Color.R > 150) == (theme == ThemeVariant.Dark), "stale system colours");
                    var controls = window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToArray();
                    Require(controls.OfType<ComboBox>().Count() == (index == 0 ? OperatingSystem.IsLinux() ? 1 : 0 : index == 2 ? 2 : index == 4 ? 3 : 0), "missing settings");
                    if (index == 4)
                        foreach (string name in new[] { "background", "stayOpen", "autoMeasure", "idleOption" })
                            Require(Field<CheckBox>(name).IsEffectivelyVisible && Field<CheckBox>(name).IsEnabled, $"{name} missing from the settings");
                    if (index == 0)
                    {
                        // Every method stays in view, side by side above the buttons and the list, with whole figures.
                        var methods = Field<MethodList>("algorithm");
                        var items = methods.Items.OfType<ListBoxItem>().ToArray();
                        double end = methods.TranslatePoint(default, window)!.Value.Y + methods.Bounds.Height;
                        Require(items.Length == GainEstimates.Methods.Length && end <= targets.TranslatePoint(default, window)!.Value.Y &&
                            controls.OfType<Button>().Where(b => Equals(b.Content, L.T("Klasör ekle")))
                                .All(b => end <= b.TranslatePoint(default, window)!.Value.Y), "method list is not above the targets");
                        foreach (var item in items)
                        {
                            var at = item.TranslatePoint(default, methods)!.Value;
                            Require(at.X >= 0 && at.X + item.Bounds.Width <= methods.Bounds.Width + 1 && at.Y == items[0].TranslatePoint(default, methods)!.Value.Y &&
                                at.Y >= 0 && at.Y + item.Bounds.Height <= methods.Bounds.Height + 1, $"method hidden at {at} of {methods.Bounds}");
                            foreach (var t in item.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.TextTrimming == Avalonia.Media.TextTrimming.None))
                                Require(t.TextLayout.Width <= t.Bounds.Width + 1, $"clipped method figure {t.Text}");
                            Require(item.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text!.StartsWith($"≈ {Fmt.Bytes(10L << 30)} (")), "method saving");
                        }
                    }
                    if (index == 2)
                    {
                        var graph = Field<SavingsChart>("chart");
                        Field<ComboBox>("chartMode").SelectedIndex = theme == ThemeVariant.Dark ? 1 : 0;
                        Field<ComboBox>("chartPeriod").SelectedIndex = 0;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        Require(graph.IsEffectivelyVisible && graph.Bounds.Height >= 72 && graph.Data.Points.Length == 7 &&
                            graph.Data.Bars == (theme == ThemeVariant.Dark), "history graph controls");
                        Require(Field<TextBlock>("chartCaption").Text == graph.Data.Caption, "stale chart caption");
                    }
                    foreach (Control c in controls.Where(c => index != 4 && c is ComboBox or Button { Content: string }))
                    {
                        var p = c.TranslatePoint(default, window)!.Value;
                        Require(p.X >= 0 && p.Y >= 0 && p.X + c.Bounds.Width <= width + 1 && p.Y + c.Bounds.Height <= height + 1,
                            $"control outside the window at {p} ({c.Bounds})");
                    }
                    var heights = controls.Where(c => c is ComboBox or Button { Content: string } and not CheckBox)
                        .GroupBy(c => Math.Round(c.Bounds.Height, 1)).Select(g => $"{g.Key} {(g.First() as Button)?.Content ?? g.First().Name ?? "list"}").ToArray();
                    Require(heights.Length == 1, $"buttons and lists of different heights: {string.Join(", ", heights)}");
                    // The settings may be longer than the page; everything else fits the window above.
                    if (index == 4)
                    {
                        var page = (ScrollViewer)((TabItem)tabs.Items[4]!).GetLogicalDescendants().OfType<ScrollViewer>().First();
                        Require(page.Extent.Width <= page.Viewport.Width + 1, "settings wider than the page");
                        foreach (string name in new[] { "Güncellemeye bak", "Geliştiriciyi destekle", "Lisanslar" })
                            Require(controls.OfType<Button>().Count(b => Equals(b.Content, L.T(name))) == 1, $"{name} missing from the settings");
                    }
                    if (index == 4)
                    {
                        double Top(Control c) => c.TranslatePoint(default, window)!.Value.Y;
                        Control Part(string text) => controls.OfType<TextBlock>().Single(t => t.Text == text);
                        double support = Top(controls.OfType<Button>().Single(b => Equals(b.Content, L.T("Geliştiriciyi destekle"))));
                        Require(Top(Field<ComboBox>("repeat")) < Top(Part(FileKinds.Title)) && Top(Part(FileKinds.NoList)) < support, "file kinds are not just above the support button");
                        Border[] frames = [.. new[] { FileKinds.YesList, FileKinds.NoList }.Select(t => Part(t).FindLogicalAncestorOfType<Border>()!)];
                        Require(Math.Abs(Top(frames[0]) - Top(frames[1])) < 1 && Math.Abs(frames[0].Bounds.Height - frames[1].Bounds.Height) < 1 &&
                            Math.Abs(frames[0].Bounds.Width - frames[1].Bounds.Width) < 1.5 && frames[0].Bounds.Right < frames[1].Bounds.Left,
                            $"file kinds are not side by side: {frames[0].Bounds} {frames[1].Bounds}");
                    }
                    if (index <= 1)
                    {
                        if (index == 0)
                        {
                            double[] middles = [.. new Control[] { Field<TextBlock>("readingNote"), Field<Button>("remove") }
                                .Select(c => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), window)!.Value.Y)];
                            Require(middles.Max() - middles.Min() <= 1, $"note and buttons not on one line: {string.Join(", ", middles)}");
                            var auto = Field<CheckBox>("autoMeasure");
                            Require(auto.IsEnabled && auto.IsChecked == false, "startup preference");
                            var button = Field<Button>("measure");
                            var right = gain.TranslatePoint(default, window)!.Value.X + gain.Bounds.Width;
                            Require(right < button.TranslatePoint(default, window)!.Value.X, "totals overlap actions");
                            foreach (var metric in new[] { count, size, gain })
                                Require(metric.IsEffectivelyVisible && metric.TextLayout.Height <= metric.Bounds.Height + 1 &&
                                    metric.TextLayout.Width <= metric.Bounds.Width + 1, $"clipped total {metric.Text}");
                        }
                        var table = controls.OfType<Table>().Single();
                        var scroller = table.Children.OfType<ScrollViewer>().Single();
                        Require(scroller.Extent.Width <= scroller.Viewport.Width + 0.5,
                            $"unnecessary horizontal scrolling ({scroller.Extent.Width} > {scroller.Viewport.Width})");
                        Require(table.List.Bounds.Height >= 56, $"too little space for rows {table.List.Bounds}");
                        var row = table.Rows[0].View;
                        var headers = table.GetVisualDescendants().OfType<TextBlock>()
                            .Where(t => !t.GetVisualAncestors().Contains(table.List)).ToArray();
                        var cells = row.Children.OfType<TextBlock>().ToArray();
                        Require(headers.Length == cells.Length && headers.Length > 0, "missing headings");
                        for (int i = 0; i < cells.Length; i++)
                        {
                            var head = headers[i];
                            Require(head.TextLayout.Height <= head.Bounds.Height + 1, $"clipped heading {head.Text}");
                            if (i != 0) Require(cells[i].TextLayout.Height <= cells[i].Bounds.Height + 1, $"clipped cell {cells[i].Text}");
                            var hx = head.TranslatePoint(default, table)!.Value.X;
                            var cx = cells[i].TranslatePoint(default, table)!.Value.X;
                            Require(Math.Abs(hx - cx) <= 1, $"heading {head.Text} at {hx}, row at {cx}");
                        }
                    }
                    views++;
                }
            }
        }
        window.Height = 580;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var answer = Dialog.Ask(window, string.Join("\n", m.Targets));
        Dispatcher.UIThread.RunJobs();
        var dialog = window.OwnedWindows.Single();
        dialog.UpdateLayout();
        if (dialog.ClientSize.Height > window.ClientSize.Height || dialog.ClientSize.Width > window.ClientSize.Width)
            throw new InvalidOperationException($"{language}: long dialog outside parent {dialog.ClientSize}");
        var message = dialog.GetVisualDescendants().OfType<ScrollViewer>().Single();
        if (message.Extent.Height <= message.Viewport.Height) throw new InvalidOperationException("Long message is not scrollable");
        dialog.Close(false);
        Dispatcher.UIThread.RunJobs();
        if (!answer.IsCompletedSuccessfully || answer.Result) throw new InvalidOperationException("Dialog did not cancel.");
        // Several targets are confirmed before a compression, with their total; "no" starts nothing. One target is not asked about.
        string Asked()
        {
            Call("Start", "compress");
            Dispatcher.UIThread.RunJobs();
            var box = window.OwnedWindows.Single();
            string text = string.Join("\n", box.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            box.Close(false);
            Dispatcher.UIThread.RunJobs();
            return text;
        }
        string asked = Asked();
        var estimates = Field<SelectionPreview>("preview");
        if (!asked.Contains(Fmt.Bytes(64L << 30)) || !asked.Contains($"≈ {Fmt.Bytes(10L << 30)}") || Field<bool>("busy") ||
            estimates.CompressQuestion([m.Targets[0]]) != null || estimates.CompressQuestion([m.Targets[0], m.Targets[0]]) != null)
            throw new InvalidOperationException($"{language}: compression question {asked}");
        string unmeasured = estimates.CompressQuestion([m.Targets[0], Path.Combine(folder, "never-measured")])!;
        if (unmeasured.Contains('≈') || unmeasured.Contains(Fmt.Bytes(32L << 30))) throw new InvalidOperationException($"{language}: partial total {unmeasured}");
        // The licence link shows this build's embedded notices, read-only and no larger than its parent.
        var sections = Field<TabControl>("tabs");
        int shown = sections.SelectedIndex;
        sections.SelectedIndex = 4;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is string t && t == L.T("Lisanslar"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        sections.SelectedIndex = shown;
        Dispatcher.UIThread.RunJobs();
        var notices = window.OwnedWindows.Single();
        notices.UpdateLayout();
        var terms = (TextBox)notices.Content!;
        if (notices.Title != L.T("Lisanslar") || !terms.IsReadOnly || !terms.IsEffectivelyVisible ||
            terms.Text != Updater.Notices() || terms.Text.Length < 100_000 ||
            new[] { "Avalonia", "SIL OPEN FONT LICENSE", "SkiaSharp", "HarfBuzz", "Tmds.DBus", "MicroCom", ".NET Runtime" }
                .Any(name => !terms.Text.Contains(name, StringComparison.Ordinal)) ||
            notices.ClientSize.Width > window.ClientSize.Width || notices.ClientSize.Height > window.ClientSize.Height)
            throw new InvalidOperationException($"{language}: licence window {notices.Title} {notices.ClientSize} {terms.Text?.Length}");
        notices.Close();
        Dispatcher.UIThread.RunJobs();
        if (window.OwnedWindows.Any()) throw new InvalidOperationException("Licence window stayed open");
        // The guide: every topic opens, in this language and inside its parent.
        sections.SelectedIndex = 4;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Button Setting(string text) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is string t && t == text);
        if (!Setting(Uninstall.Option).IsEffectivelyVisible) throw new InvalidOperationException($"{language}: no uninstall button");
        Setting(Guide.Title).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        sections.SelectedIndex = shown;
        Dispatcher.UIThread.RunJobs();
        var guide = window.OwnedWindows.Single();
        guide.UpdateLayout();
        var topics = guide.GetVisualDescendants().OfType<ListBox>().Single();
        var reading = guide.GetVisualDescendants().OfType<TextBox>().Single();
        var expected = Guide.Sections(Field<Memory>("memory").ProfileFile);
        for (int i = 0; i < expected.Count; i++)
        {
            topics.SelectedIndex = i;
            Dispatcher.UIThread.RunJobs();
            if (topics.ItemCount != expected.Count || reading.Text != expected[i].Text || !reading.IsReadOnly || !reading.IsEffectivelyVisible)
                throw new InvalidOperationException($"{language}: guide topic {i}");
        }
        if (guide.Title != Guide.Title || guide.ClientSize.Width > window.ClientSize.Width || guide.ClientSize.Height > window.ClientSize.Height)
            throw new InvalidOperationException($"{language}: guide window {guide.ClientSize}");
        guide.Close();
        Dispatcher.UIThread.RunJobs();
        if (window.OwnedWindows.Any()) throw new InvalidOperationException("Guide stayed open");
        tabs.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        targets.List.SelectedIndex = 0;
        Call("RemoveSelected");
        if (count.Text != "1 / 23" || size.Text != Fmt.Bytes(32L << 30))
            throw new InvalidOperationException("Removed target still counted");
        targets.List.SelectAll();
        Call("RemoveSelected");
        Dispatcher.UIThread.RunJobs();
        if (!Field<Control>("welcome").IsEffectivelyVisible || Field<Control>("selectionBar").IsVisible || targets.IsVisible)
            throw new InvalidOperationException("Start screen did not return");
        window.Close();
        // The window has written its new selection. An older copy must not overwrite it.
        if (m.Save() || !m.IsStale) throw new IOException("Accepted a stale profile.");
        var updated = Memory.Load();
        updated.Targets = [.. m.Targets];
        updated.Suggestions = [.. m.Suggestions];
        if (!updated.Save()) throw new IOException("Unable to reset the test memory.");
        m = updated;
    }
    FeatureChecks.Swap(Path.Combine(folder, "empty.json"));
    Console.WriteLine($"{Platform.System} - {views} views passed.");
}
finally
{
    foreach (string profile in new[] { "memory.json", "empty.json" })
        foreach (string suffix in new[] { "", ".protection.json", ".lock" })
            File.Delete(Path.Combine(folder, profile + suffix));
    Directory.Delete(folder);
}
