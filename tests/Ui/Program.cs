using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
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
    m.Targets = Enumerable.Range(1, 24).Select(n => $"/example/Games & Tools/{new string('a', 100)}/{n}.bin").ToList();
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
    int views = 0;
    foreach (var (language, _) in L.Languages)
    {
        Environment.SetEnvironmentVariable("ROMREDUX_LANG", language);
        var empty = new MainWindow(Path.Combine(folder, "empty.json")) { Width = 860, Height = 580 };
        empty.Show();
        Dispatcher.UIThread.RunJobs();
        empty.UpdateLayout();
        var first = empty.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToArray();
        if (first.Any(c => c is Table or ProgressBar or TextBox) || first.OfType<ComboBox>().Count() != 2 ||
            !first.OfType<Button>().Any(b => Equals(b.Content, L.T("Klasör ekle")) && b.IsEnabled) ||
            !first.OfType<Button>().Any(b => Equals(b.Content, L.T("Dosya ekle")) && b.IsEnabled) ||
            first.OfType<Button>().Any(b => Equals(b.Content, L.T("Ölç")) || Equals(b.Content, L.T("Sıkıştır"))))
            throw new InvalidOperationException($"{language}: wrong first-use actions");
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
                for (int index = 0; index < 4; index++)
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
                    Require(controls.OfType<ComboBox>().Count() == (index == 0 ? OperatingSystem.IsLinux() ? 4 : 3 : index == 2 ? 4 : 2), "missing settings");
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
                    foreach (Control c in controls.Where(c => c is ComboBox or Button { Content: string }))
                    {
                        var p = c.TranslatePoint(default, window)!.Value;
                        Require(p.X >= 0 && p.Y >= 0 && p.X + c.Bounds.Width <= width + 1 && p.Y + c.Bounds.Height <= height + 1,
                            $"control outside the window at {p} ({c.Bounds})");
                    }
                    var licence = controls.OfType<Button>().Single(b => b.Content is TextBlock t && t.Text == L.T("Lisanslar"));
                    var corner = licence.TranslatePoint(default, window)!.Value;
                    Require(corner.X >= 0 && corner.Y >= 0 && corner.X + licence.Bounds.Width <= width + 1 &&
                        corner.Y + licence.Bounds.Height <= height + 1, $"licence link outside the window at {corner}");
                    if (index <= 1)
                    {
                        if (index == 0)
                        {
                            var auto = Field<CheckBox>("autoMeasure");
                            Require(auto.IsEffectivelyVisible && auto.IsEnabled && auto.IsChecked == false, "startup preference");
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
        // The licence link shows this build's embedded notices, read-only and no larger than its parent.
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is TextBlock t && t.Text == L.T("Lisanslar"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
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
    Console.WriteLine($"{Platform.System} - {views} views passed.");
}
finally
{
    foreach (string profile in new[] { "memory.json", "empty.json" })
        foreach (string suffix in new[] { "", ".protection.json", ".lock" })
            File.Delete(Path.Combine(folder, profile + suffix));
    Directory.Delete(folder);
}
