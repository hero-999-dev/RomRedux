using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace RomRedux;

/// <summary>The Windows window, tab for tab and word for word, in Avalonia.</summary>
sealed class MainWindow : Window
{
    const string AppTitle = "RomRedux";

    static readonly IBrush Gray = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x7A));
    static readonly IBrush Amber = new SolidColorBrush(Color.FromRgb(0x8A, 0x5A, 0x00));
    static readonly IBrush FailedColor = new SolidColorBrush(Color.FromRgb(0xB0, 0x3A, 0x1E));

    readonly Memory memory;
    readonly bool elevated = Platform.Elevated;
    readonly DiskPanel disks = new() { Margin = new Thickness(3, 0, 3, 6) };
    readonly TabControl tabs = new();
    readonly Table targets = new(
        ["Klasör / dosya", "Boyut", "Diskte", "Kazanç", "Durum", "Son sıkıştırma"],
        [340, 90, 90, 140, 190, 140], [false, true, true, true, false, false], checks: true, sortable: false);
    readonly TreeView history = new() { SelectionMode = SelectionMode.Single };
    readonly Table suggestions = new(
        SuggestTitles, [320, 90, 95, 140, 325], [false, true, true, true, false], checks: true, sortable: true);
    readonly ListBox excluded = new();
    readonly ComboBox algorithm = new() { MinWidth = 260, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly ProgressBar progress = new() { Height = 20, Minimum = 0, Maximum = 1000, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock progressText = Line();
    readonly TextBlock currentFile = Line();
    readonly TextBlock historySummary = Line(bold: true);
    readonly TextBlock scanSummary = Line(bold: true);
    readonly TextBlock scanStatus = Line();
    readonly TextBlock pickSummary = Line(bold: true);
    readonly TextBox result = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 124 };
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly List<Button> idleButtons = [];
    readonly Button stop, stopScan;

    Engine? engine;
    CancellationTokenSource? cts;
    bool busy, scanning, closeWhenDone, asking;

    // The suggestions' columns; a click on a head sorts by it, largest estimated gain first until then.
    static readonly string[] SuggestTitles = ["Klasör", "Boyut", "Sıkışabilir", "Tahmini kazanç", "Öneri"];
    int suggestSort = 3;
    bool suggestDescending = true;
    int ticks;

    public MainWindow() : this(null) { }

    public MainWindow(string? memoryFile)
    {
        memory = Memory.Load(memoryFile);
        Title = elevated ? AppTitle + " (yönetici)" : AppTitle;
        Width = 1040;
        Height = 700;
        MinWidth = 860;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = LoadIcon();

        stop = Btn("Durdur", StopRun, idleOnly: false);
        stopScan = Btn("Durdur", StopRun, idleOnly: false);
        stop.IsEnabled = stopScan.IsEnabled = false;
        scanStatus.Foreground = Gray;
        currentFile.Foreground = Gray;

        tabs.Items.Add(Page("Sıkıştır", BuildCompressPage()));
        tabs.Items.Add(Page("Öneriler", BuildSuggestPage()));
        tabs.Items.Add(Page("Hafıza", BuildHistoryPage()));
        tabs.Items.Add(Page("Korunanlar", BuildProtectedPage()));
        var root = Grid("Auto,Auto,Auto,*,Auto", disks, BuildAdminStrip(), BuildUpdateStrip(), tabs, BuildVersionBar());
        root.Margin = new Thickness(10);
        Content = root;

        foreach (string path in memory.Targets) NewRow(path);
        FillSuggestions();
        FillHistory();
        FillProtected();
        progressText.Text = "Hazır";
        result.Text = Updater.JustUpdated
            ? $"RomRedux {Updater.CurrentText} sürümüne güncellendi. Liste, hafıza ve Korunanlar olduğu gibi duruyor."
            : "Klasör ekle ile başla ya da klasörleri listeye sürükle. İşaretli olanlar ölçülür ve sıkıştırılır.";
        List<string> recovered = Platform.Recover();
        if (recovered.Count > 0)
            result.Text = "Önceki bir işlem yarıda kalmış; arkasında kalanlar toparlandı:\n" + string.Join("\n", recovered.Take(12));
        tick.Tick += OnTick;
        Opened += (_, _) =>
        {
            disks.Reload();
            tick.Start();
            _ = CheckUpdate(manual: false);
        };
        Closing += OnClosing;
    }

    // ---------------------------------------------------------------- layout

    static Grid Grid(string rows, params Control[] children)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions(rows) };
        for (int i = 0; i < children.Length; i++)
        {
            Avalonia.Controls.Grid.SetRow(children[i], i);
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    static TabItem Page(string title, Control content) => new() { Header = title, FontSize = 16, Content = new Border { Padding = new Thickness(8), Child = content } };

    static TextBlock Line(bool bold = false) => new()
    {
        Height = 22,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        Padding = new Thickness(0, 3, 0, 0),
    };

    static WrapPanel Bar() => new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };

    static TextBlock Text(string text, double bottom = 6) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom) };

    Button Btn(string text, Action click, bool idleOnly = true, bool bold = false)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(10, 4),
            Margin = new Thickness(0, 0, 6, 6),
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        };
        button.Click += (_, _) => click();
        if (idleOnly) idleButtons.Add(button);
        return button;
    }

    Control BuildAdminStrip()
    {
        WrapPanel strip = Bar();
        strip.Margin = new Thickness(3, 0, 3, 4);
        strip.IsVisible = !elevated;
        strip.Children.Add(new TextBlock
        {
            Text = Platform.AdminNote,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = Platform.CanRestartAsAdmin ? 700 : 1000,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 6),
            Foreground = Amber,
        });
        if (Platform.CanRestartAsAdmin) strip.Children.Add(Btn("Yönetici olarak yeniden başlat", RestartAsAdmin));
        return strip;
    }

    // ---------------------------------------------------------------- update

    static readonly IBrush Blue = new SolidColorBrush(Color.FromRgb(0x1F, 0x5F, 0x9E));
    readonly WrapPanel updateStrip = Bar();
    readonly TextBlock updateText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 6), FontWeight = FontWeight.Bold, Foreground = Blue, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
    Release? offered;
    bool updating;

    Control BuildUpdateStrip()
    {
        updateStrip.Margin = new Thickness(3, 0, 3, 4);
        updateStrip.IsVisible = false;
        updateStrip.Children.Add(updateText);
        updateStrip.Children.Add(Btn("Güncelle", () => _ = InstallUpdate()));
        updateStrip.Children.Add(Btn("Sürüm notları", () => { if (offered != null) Updater.Open(offered.Page); }, idleOnly: false));
        updateStrip.Children.Add(Btn("Sonra", () => updateStrip.IsVisible = false, idleOnly: false));
        return updateStrip;
    }

    Control BuildVersionBar()
    {
        WrapPanel bar = Bar();
        bar.Margin = new Thickness(3, 6, 3, 0);
        bar.Children.Add(new TextBlock
        {
            Text = $"RomRedux {Updater.CurrentText}",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 6),
            Foreground = Gray,
        });
        bar.Children.Add(Btn("Güncellemeye bak", () => _ = CheckUpdate(manual: true), idleOnly: false));
        return bar;
    }

    /// <summary>One look at GitHub's latest release; quiet at start, it answers when the button asked.</summary>
    async Task CheckUpdate(bool manual)
    {
        if (updating) return;
        Release? latest;
        try
        {
            latest = await Updater.Latest();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (manual) await Tell("GitHub'a ulaşılamadı; internet bağlantısını sonra yeniden dene.\n\n" + e.Message);
            return;
        }
        if (latest == null || !Updater.IsNewer(latest))
        {
            updateStrip.IsVisible = false;
            if (manual) await Tell($"Bu en son sürüm: RomRedux {Updater.CurrentText}.");
            return;
        }
        offered = latest;
        updateText.Text = $"Yeni sürüm var: RomRedux {latest.Version.ToString(3)} (bu kopya {Updater.CurrentText}).";
        updateStrip.IsVisible = true;
    }

    public async Task InstallUpdate(bool askFirst = true)
    {
        if (offered is not { } release || updating) return;
        if (busy)
        {
            await Tell("Önce süren işlemin bitmesini bekle.");
            return;
        }
        if (Updater.CannotInstall(release) is { } why)
        {
            if (await Ask(why + "\n\nİndirme sayfası tarayıcıda açılsın mı?")) Updater.Open(release.Page);
            return;
        }
        if (askFirst && !await Ask($"RomRedux {release.Version.ToString(3)} GitHub'dan indirilip kurulsun mu?\n\n" +
                 "Uygulama kapanıp yeni sürümle yeniden açılır. Liste, hafıza ve Korunanlar olduğu gibi kalır; dosyalara dokunulmaz."))
            return;
        updating = true;
        SetBusy(true);
        progress.IsIndeterminate = false;
        string head = $"RomRedux {release.Version.ToString(3)} indiriliyor";
        updateText.Text = progressText.Text = head + "…";
        var report = new Progress<double>(f =>
        {
            progress.Value = Math.Clamp(f * progress.Maximum, 0, progress.Maximum);
            updateText.Text = progressText.Text = $"{head} · %{f * 100:0}";
        });
        try
        {
            await Updater.Install(release, report);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            updating = false;
            SetBusy(false);
            progressText.Text = "Hazır";
            updateText.Text = $"Yeni sürüm var: RomRedux {release.Version.ToString(3)} (bu kopya {Updater.CurrentText}).";
            await Tell("Güncelleme yapılamadı; bu kopya olduğu gibi duruyor.\n\n" + e.Message);
            return;
        }
        memory.Save();
        SetBusy(false);
        try
        {
            Updater.Restart();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            updating = false;
            await Tell("Yeni sürüm kuruldu ama açılamadı; RomRedux'u kapatıp yeniden aç.\n\n" + e.Message);
            return;
        }
        Close();
    }

    Control BuildCompressPage()
    {
        WrapPanel bar = Bar();
        bar.Children.Add(Btn("Klasör ekle", () => _ = AddFolder()));
        bar.Children.Add(Btn("Dosya ekle", () => _ = AddFile()));
        bar.Children.Add(Btn("Listeden kaldır", RemoveSelected));
        bar.Children.Add(Btn("Ölç", () => _ = Start("measure")));
        bar.Children.Add(new TextBlock { Text = "Yöntem:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 6, 6) });
        foreach (var (_, label) in Platform.Algorithms) algorithm.Items.Add(label);
        int saved = Array.FindIndex(Platform.Algorithms, a => a.Value.ToString() == memory.Algorithm);
        algorithm.SelectedIndex = Math.Max(0, saved);
        algorithm.SelectionChanged += (_, _) =>
        {
            if (algorithm.SelectedIndex < 0) return;
            memory.Algorithm = Method.ToString();
            memory.Save();
        };
        algorithm.Margin = new Thickness(0, 0, 10, 6);
        bar.Children.Add(algorithm);
        bar.Children.Add(Btn("Sıkıştır", () => _ = Start("compress"), bold: true));
        bar.Children.Add(Btn("Geri aç", () => _ = Decompress(CheckedPaths())));
        bar.Children.Add(stop);

        DragDrop.SetAllowDrop(targets, true);
        targets.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = !busy && Dropped(e) is { Count: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;
        });
        targets.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (!busy && Dropped(e) is { Count: > 0 } paths) _ = AddTargets(paths);
        });

        return Grid("Auto,*,Auto,Auto,Auto,Auto", bar, targets, progress, progressText, currentFile, result);
    }

    static List<string> Dropped(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];

    Control BuildSuggestPage()
    {
        WrapPanel bar = Bar();
        bar.Children.Add(Btn("Bilgisayarı tara", () => _ = RunScanAsync(), bold: true));
        bar.Children.Add(Btn("Tüm önerilenleri seç", () => _ = CheckAdvised()));
        bar.Children.Add(Btn("Seçimi temizle", UncheckSuggestions));
        bar.Children.Add(Btn("İşaretlileri listeye ekle", () => _ = AddSuggested()));
        bar.Children.Add(Btn("İşaretlileri korunanlara al", () => _ = ProtectSuggested()));
        bar.Children.Add(stopScan);
        suggestions.HeadClicked += SortSuggestions;
        suggestions.CheckChanged += ShowPicked;
        return Grid("Auto,Auto,Auto,*,Auto,Auto", Text(Platform.ScanIntro), bar, scanSummary, suggestions, pickSummary, scanStatus);
    }

    Control BuildHistoryPage()
    {
        WrapPanel bar = Bar();
        bar.Margin = new Thickness(0, 6, 0, 0);
        bar.Children.Add(Btn("Seçileni geri aç", () => _ = UndoFromHistory()));
        bar.Children.Add(Btn("Kaydı sil", () => _ = DeleteHistoryEntry()));
        bar.Children.Add(Btn("Geçmişi temizle", () => _ = ClearHistory()));
        return Grid("Auto,*,Auto", historySummary, history, bar);
    }

    Control BuildProtectedPage()
    {
        WrapPanel bar = Bar();
        bar.Margin = new Thickness(0, 6, 0, 0);
        bar.Children.Add(Btn("Klasör ekle", () => _ = AddProtected()));
        bar.Children.Add(Btn("Kaldır", RemoveProtected));
        return Grid("Auto,*,Auto",
            Text("Bu klasörlere hiçbir işlem girmez; seçilen bir klasörün içinde olsalar bile atlanırlar. Sabit olanlar kaldırılamaz."),
            excluded, bar);
    }

    // The pixel cube, drawn by tools\Make-Icon.ps1.
    static WindowIcon LoadIcon()
    {
        using Stream stream = typeof(MainWindow).Assembly.GetManifestResourceStream("RomRedux.png")!;
        return new WindowIcon(stream);
    }

    // ---------------------------------------------------------------- window

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!busy) return;
        e.Cancel = true;
        if (closeWhenDone || asking) return;
        asking = true;
        Dispatcher.UIThread.Post(async () =>
        {
            bool yes = await Ask("İşlem sürüyor. Durdurulup kapatılsın mı?\n\nBiten dosyalar olduğu gibi kalır, yarım dosya olmaz.");
            asking = false;
            if (!yes) return;
            closeWhenDone = true;
            if (busy) StopRun(); else Close();
        });
    }

    Task Tell(string text) => Dialog.Tell(this, text);

    Task<bool> Ask(string text) => Dialog.Ask(this, text);

    void RestartAsAdmin()
    {
        // The approval refused, the window stays as it is.
        if (Platform.RestartAsAdmin()) Close();
    }

    Algorithm Method => Platform.Algorithms[Math.Max(0, algorithm.SelectedIndex)].Value;

    void OnTick(object? sender, EventArgs e)
    {
        if (++ticks % 25 == 0) disks.Reload();
        if (!busy || engine is not { } eng) return;
        if (!eng.Working)
        {
            progressText.Text = $"{eng.Phase} · {eng.ScannedFiles:N0} dosya";
            if (scanning) scanStatus.Text = $"{progressText.Text} · {eng.CurrentFile}";
            return;
        }
        long total = Interlocked.Read(ref eng.TotalBytes), done = Interlocked.Read(ref eng.DoneBytes);
        progress.IsIndeterminate = false;
        progress.Value = total > 0 ? Math.Min(progress.Maximum, done * progress.Maximum / total) : progress.Maximum;
        TimeSpan spent = eng.Work.Elapsed;
        string left = done > 0 && done < total && spent.TotalSeconds >= 3
            ? " · kalan ~" + Fmt.Duration(TimeSpan.FromSeconds(spent.TotalSeconds * (total - done) / done))
            : "";
        progressText.Text = $"{eng.Phase} · {Fmt.Percent(done, total)} · {Fmt.Bytes(done)} / {Fmt.Bytes(total)} · " +
            $"{eng.DoneFiles:N0} / {eng.TotalFiles:N0} dosya · geçen {Fmt.Duration(spent)}{left}";
        currentFile.Text = eng.CurrentFile;
    }

    // ---------------------------------------------------------------- the list

    const string Unmeasured = "ölçülmedi";

    // Where the system tells no file's own compressed size, the sizes come from the disk's free space.
    static string Approx => Native.PerFileSizes ? "" : "≈ ";

    TableRow NewRow(string path) => targets.Add(path, [path, "–", "–", "–", Unmeasured, LastCompressed(path)], isChecked: true);

    /// <summary>When the path was last compressed, as the list shows it; opened back since then, it says so.</summary>
    string LastCompressed(string path)
    {
        HistoryEntry? last = memory.History.LastOrDefault(h => Platform.Paths.Equals(h.Path, path));
        return last == null ? "–" : last.Action == "compress" ? Date(last.When) : "geri açıldı";
    }

    static string Date(DateTime when) => when.ToString("dd.MM.yyyy HH:mm", Fmt.Tr);

    TableRow? Row(string path) => targets.Rows.FirstOrDefault(r => Platform.Paths.Equals((string)r.Tag, path));

    List<string> CheckedPaths() => targets.Checked.Select(r => (string)r.Tag).ToList();

    void SaveTargets()
    {
        memory.Targets = targets.Rows.Select(r => (string)r.Tag).ToList();
        memory.Save();
    }

    async Task AddTargets(IEnumerable<string> paths, bool measure = true)
    {
        var added = new List<string>();
        foreach (string raw in paths)
        {
            string path;
            try { path = Engine.Normalize(raw); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (Row(path) != null || (!Directory.Exists(path) && !File.Exists(path))) continue;
            if (Platform.Refusal(path, new Engine(memory.Excluded)) is { } why)
            {
                await Tell($"{path}\n\n{why}");
                continue;
            }
            NewRow(path);
            added.Add(path);
        }
        if (added.Count == 0) return;
        SaveTargets();
        FillSuggestions();
        if (measure) await RunAsync("measure", added);
    }

    async Task AddFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Sıkıştırılacak klasörleri seç", AllowMultiple = true });
        await AddTargets(picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    async Task AddFile()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Sıkıştırılacak dosyaları seç", AllowMultiple = true });
        await AddTargets(picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    void RemoveSelected()
    {
        List<TableRow> rows = targets.Selected;
        if (rows.Count == 0) return;
        foreach (TableRow row in rows) targets.Remove(row);
        SaveTargets();
        FillSuggestions();
    }

    // ---------------------------------------------------------------- runs

    async Task Start(string action)
    {
        List<string> paths = CheckedPaths();
        if (paths.Count == 0)
        {
            await Tell("Önce listeden en az bir klasör ya da dosya işaretle.");
            return;
        }
        await RunAsync(action, paths);
    }

    async Task Decompress(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            await Tell("Önce listeden en az bir klasör ya da dosya işaretle.");
            return;
        }
        if (!await Ask($"{paths.Count} hedef sıkıştırılmamış haline döndürülecek ve disk yeniden dolacak. Devam edilsin mi?")) return;
        await RunAsync("decompress", paths);
    }

    void StopRun()
    {
        cts?.Cancel();
        stop.IsEnabled = stopScan.IsEnabled = false;
    }

    void SetBusy(bool on)
    {
        busy = on;
        foreach (Button button in idleButtons) button.IsEnabled = !on;
        algorithm.IsEnabled = !on;
        stop.IsEnabled = stopScan.IsEnabled = on;
        progress.IsIndeterminate = on;
        if (on) progress.Value = 0; else currentFile.Text = "";
    }

    static string RunningWarning(List<string> running) =>
        $"Bu klasörlerden çalışan program var: {string.Join(", ", running.Take(8))}{(running.Count > 8 ? $" ve {running.Count - 8} tane daha" : "")}.\n\n" +
        "Açık bir programın dosyaları \"kullanımda\" diye atlanır, hiçbiri bozulmaz; ama en çok yeri programı kapatıp " +
        "sonra başlatmak açar. Yine de şimdi başlansın mı?";

    async Task RunAsync(string action, IReadOnlyList<string> paths)
    {
        if (busy || paths.Count == 0) return;
        // Busy from the first moment: the look for running programs takes a while and a second click must wait for it.
        SetBusy(true);
        if (action != "measure" && await Task.Run(() => Engine.RunningFrom(paths)) is { Count: > 0 } running &&
            !await Ask(RunningWarning(running)))
        {
            SetBusy(false);
            return;
        }
        Engine eng = engine = new Engine(memory.Excluded);
        cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        Algorithm method = Method;
        Dictionary<string, long> freeBefore = paths.Select(Native.VolumeOf).Distinct(Platform.Paths).ToDictionary(d => d, FreeOf, Platform.Paths);
        foreach (string path in paths)
        {
            if (Row(path) is { } row) row[4] = action == "measure" ? "ölçülüyor…" : "işleniyor…";
        }

        var watch = Stopwatch.StartNew();
        List<TargetResult>? results = null;
        string? problem = null;
        try
        {
            results = await Task.Run(() => action switch
            {
                "compress" => eng.Compress(paths, method, token),
                "decompress" => eng.Decompress(paths, token),
                _ => eng.Measure(paths, token),
            });
        }
        catch (OperationCanceledException)
        {
            problem = "Durduruldu; hiçbir dosyaya dokunulmadı.";
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            problem = e.Message;
        }
        watch.Stop();
        // A copy a crash of the window would have left is cleared now, not at the next start.
        List<string> recovered = action == "measure" ? [] : Platform.Recover();

        if (results != null)
        {
            foreach (TargetResult r in results) ShowRow(r, action, eng.Cancelled);
            if (action != "measure")
            {
                DateTime now = DateTime.Now;
                var report = new RunReport { Elevated = elevated };
                foreach (var (drive, free) in freeBefore) report.Free.Add((drive, free, FreeOf(drive)));
                foreach (TargetResult r in results)
                {
                    if (!r.Failures.IsEmpty)
                        report.Failed.Add((r.Path, r.Failures.OrderBy(f => f.Path, Platform.Paths).ToList()));
                }
                string run = memory.SaveReport(now, action, report);
                foreach (TargetResult r in results)
                {
                    memory.History.Add(new HistoryEntry
                    {
                        When = now,
                        Run = run,
                        Action = action,
                        Path = r.Path,
                        Algorithm = action == "compress" ? method.ToString().ToUpperInvariant() : "",
                        Before = r.DiskBefore,
                        After = r.DiskAfter,
                        Files = r.Files,
                        Changed = r.Changed,
                        Skipped = r.Skipped,
                        Failed = r.Failed,
                        Seconds = Math.Round(watch.Elapsed.TotalSeconds / results.Count, 1),
                        Cancelled = eng.Cancelled,
                    });
                }
                // A compressed folder is no longer a candidate; its estimate would only mislead.
                if (action == "compress" && !eng.Cancelled)
                    memory.Suggestions.RemoveAll(s => paths.Contains(s.Path, Platform.Paths));
                memory.Save();
                FillHistory();
                FillSuggestions();
                result.Text = Summary(action, results, eng, watch.Elapsed, report);
            }
        }
        else
        {
            foreach (string path in paths)
            {
                if (Row(path) is { } row) row[4] = "yapılmadı";
            }
            result.Text = problem;
        }
        if (recovered.Count > 0) result.Text += "\nYarıda kalan kopyalar toparlandı:\n" + string.Join("\n", recovered.Take(8));

        SetBusy(false);
        progress.Value = results != null && !eng.Cancelled ? progress.Maximum : 0;
        progressText.Text = results == null || eng.Cancelled ? "Durdu" : action == "measure" ? "Ölçüldü" : "Bitti";
        disks.Reload();
        engine = null;
        cts.Dispose();
        cts = null;
        if (closeWhenDone) Close();
    }

    static long FreeOf(string root)
    {
        try { return new DriveInfo(root).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return 0; }
    }

    void ShowRow(TargetResult r, string action, bool cancelled)
    {
        if (Row(r.Path) is not { } row) return;
        long saved = r.Logical - r.DiskAfter;
        row[1] = Fmt.Bytes(r.Logical);
        row[2] = Native.PerFileSizes || action != "measure" ? Approx + Fmt.Bytes(r.DiskAfter) : "–";
        row[3] = saved > 0 && (Native.PerFileSizes || action != "measure") ? $"{Approx}{Fmt.Bytes(saved)} ({Fmt.Percent(saved, r.Logical)})" : "–";
        string done = action == "compress" ? "sıkıştırıldı" : "geri açıldı";
        // Btrfs says whether a file is compressed, not how small it became: the measure counts the files.
        bool packed = Native.PerFileSizes ? saved > 0 : r.AlreadyCompressed > 0;
        string measured = !packed ? "sıkıştırılmamış"
            : Native.PerFileSizes ? "sıkıştırılmış"
            : $"{r.AlreadyCompressed:N0} / {r.Files:N0} dosya sıkıştırılmış";
        row[4] =
            r.Files == 0 ? "dosya yok ya da erişilemedi"
            : action == "measure" ? measured
            : cancelled ? "durduruldu, yarım kaldı"
            : r.Failed > 0 ? $"{done}, {r.Failed:N0} başarısız"
            : done;
    }

    string Summary(string action, List<TargetResult> results, Engine eng, TimeSpan elapsed, RunReport report)
    {
        bool compress = action == "compress";
        long before = results.Sum(r => r.DiskBefore), after = results.Sum(r => r.DiskAfter);
        int changed = results.Sum(r => r.Changed), skipped = results.Sum(r => r.Skipped), failed = results.Sum(r => r.Failed);

        var text = new StringBuilder();
        text.AppendLine($"{(compress ? "Sıkıştırma" : "Geri açma")} {(eng.Cancelled ? "durduruldu" : "bitti")} · {results.Count} hedef · süre {Fmt.Duration(elapsed)}");
        text.AppendLine(compress
            ? $"Diskte: {Approx}{Fmt.Bytes(before)} → {Fmt.Bytes(after)} · kazanç {Fmt.Bytes(before - after)} ({Fmt.Percent(before - after, before)})"
            : $"Diskte: {Approx}{Fmt.Bytes(before)} → {Fmt.Bytes(after)} · {Fmt.Bytes(after - before)} geri doldu");
        text.AppendLine($"Dosyalar: {changed:N0} {(compress ? "sıkıştırıldı" : "geri açıldı")} · {skipped:N0} atlandı · {failed:N0} başarısız");
        foreach (var (drive, free, now) in report.Free)
            text.AppendLine($"Boş alan ({DriveName(drive)}): {Fmt.Bytes(free)} → {Fmt.Bytes(now)}");
        if (Platform.FreeNote is { } note) text.AppendLine(note);
        if (compress && skipped > 0)
            text.AppendLine("Atlananlar: küçük, zaten sıkıştırılmış ya da sıkışmayan türde (video, resim, arşiv) dosyalar.");
        if (failed > 0)
        {
            if (eng.AccessDenied > 0 && !elevated)
                text.AppendLine($"{eng.AccessDenied:N0} dosyaya erişim reddedildi: {(Platform.CanRestartAsAdmin ? "yönetici olarak yeniden başlatıp tekrar dene" : "yönetici olarak açıp tekrar dene")}.");
            text.AppendLine("Başarısız dosyalardan örnekler:");
            foreach (string error in eng.Errors.Take(8)) text.AppendLine("  " + error);
            text.AppendLine("Hepsi sebebiyle birlikte Hafıza sekmesinde, bu işlemin raporunda.");
        }
        return text.ToString().TrimEnd();
    }

    static string DriveName(string drive) => drive.Length > 1 ? drive.TrimEnd('\\', '/') : drive;

    // ---------------------------------------------------------------- suggestions

    async Task RunScanAsync()
    {
        if (busy) return;
        SetBusy(true);
        scanning = true;
        Engine eng = engine = new Engine(memory.Excluded);
        cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        List<Suggestion>? found = null;
        string problem = "Tarama durduruldu; önceki öneriler duruyor.";
        try
        {
            found = await Task.Run(() => eng.Suggest(token));
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user: the earlier suggestions stay.
        }
        catch (Exception e) when (e is AggregateException or IOException or UnauthorizedAccessException)
        {
            problem = "Tarama yarıda kaldı: " + (e.InnerException ?? e).Message;
        }

        if (found != null)
        {
            memory.Suggestions = found;
            memory.ScanDate = DateTime.Now;
            memory.Save();
            FillSuggestions();
        }
        scanning = false;
        SetBusy(false);
        scanStatus.Text = found == null ? problem : $"Tarama bitti · {eng.ScannedFiles:N0} dosyaya bakıldı.";
        progressText.Text = found == null ? "Durdu" : "Hazır";
        engine = null;
        cts.Dispose();
        cts = null;
        if (closeWhenDone) Close();
    }

    /// <summary>
    /// The verdict first, then what else the user should know. A file that is written to loses its compression,
    /// so the verdict goes by the share of the folder that changed in the last 14 days:
    /// under a fifth "Uygun", under a half "Kısmen", otherwise "Önerilmez".
    /// </summary>
    (string Text, IBrush? Color, int Rank) Verdict(Suggestion s)
    {
        long changed = s.Logical > 0 ? 100 * s.RecentBytes / s.Logical : 0;
        string text = changed < 20 ? "Uygun"
            : changed < 50 ? $"Kısmen: 14 günde %{changed}'i değişti, o kısım geri açılır"
            : $"Önerilmez: 14 günde %{changed}'i değişti, kazanç kalmaz";
        IBrush? color = changed < 20 ? null : changed < 50 ? Amber : FailedColor;
        if (changed < 50 && !elevated && Platform.IsAdminFolder(s.Path)) text += ", yönetici olarak açınca";
        if (changed < 20 && Native.PerFileSizes && s.OnDisk < s.Logical - s.Logical / 50) text += ", bir kısmı zaten sıkıştırılmış";
        return (text, color, changed < 20 ? 0 : changed < 50 ? 1 : 2);
    }

    /// <summary>Orders the suggestions by a column; the same column again turns the order round.</summary>
    void SortSuggestions(int column)
    {
        // Sizes start with the largest; names start at A and verdicts with "Uygun".
        suggestDescending = column == suggestSort ? !suggestDescending : column is 1 or 2 or 3;
        suggestSort = column;
        FillSuggestions();
    }

    List<Suggestion> Picked() => suggestions.Checked.Select(r => (Suggestion)r.Tag).ToList();

    void FillSuggestions()
    {
        var marked = new HashSet<string>(Picked().Select(s => s.Path), Platform.Paths);
        // A folder that is in the compress list is no longer a suggestion; it comes back when it leaves that list.
        var rows = memory.Suggestions.Where(s => Directory.Exists(s.Path) && Row(s.Path) == null).Select(s => (Folder: s, Verdict: Verdict(s))).ToList();
        rows.Sort((a, b) =>
        {
            int order = suggestSort switch
            {
                0 => string.Compare(a.Folder.Path, b.Folder.Path, true, Fmt.Tr),
                1 => a.Folder.Logical.CompareTo(b.Folder.Logical),
                2 => a.Folder.Compressible.CompareTo(b.Folder.Compressible),
                3 => a.Folder.EstimatedGain.CompareTo(b.Folder.EstimatedGain),
                _ => a.Verdict.Rank.CompareTo(b.Verdict.Rank),
            };
            if (suggestDescending) order = -order;
            // Equal rows, as the many "Uygun" ones are, go by the larger gain.
            return order != 0 ? order : b.Folder.EstimatedGain.CompareTo(a.Folder.EstimatedGain);
        });

        suggestions.Clear();
        long total = 0;
        foreach (var (s, verdict) in rows)
        {
            if (verdict.Rank < 2) total += s.EstimatedGain;
            suggestions.Add(s,
            [
                s.Path,
                Fmt.Bytes(s.Logical),
                Fmt.Bytes(s.Compressible),
                $"≈ {Fmt.Bytes(s.EstimatedGain)} ({Fmt.Percent(s.EstimatedGain, s.Logical)})",
                verdict.Text,
            ], marked.Contains(s.Path), verdict.Color);
        }
        for (int i = 0; i < SuggestTitles.Length; i++)
            suggestions.SetHead(i, SuggestTitles[i] + (i != suggestSort ? "" : suggestDescending ? " ▼" : " ▲"));
        ShowPicked();
        string when = memory.ScanDate?.ToString("dd.MM.yyyy HH:mm", Fmt.Tr) ?? "";
        scanSummary.Text =
            memory.ScanDate == null ? "Henüz tarama yapılmadı."
            : suggestions.Rows.Count == 0 ? $"Son tarama: {when} · sıkıştırmaya değer klasör bulunamadı"
            : $"Son tarama: {when} · {suggestions.Rows.Count} aday · önerilmeyenler dışında tahmini kazanç ≈ {Fmt.Bytes(total)}";
    }

    /// <summary>Says under the list what the ticked rows add up to.</summary>
    void ShowPicked()
    {
        List<Suggestion> picked = Picked();
        pickSummary.Text = picked.Count == 0 ? "İşaretli klasör yok."
            : $"İşaretli: {picked.Count} klasör · {Fmt.Bytes(picked.Sum(s => s.Logical))} · tahmini kazanç ≈ {Fmt.Bytes(picked.Sum(s => s.EstimatedGain))}";
    }

    /// <summary>Ticks every "Uygun" row.</summary>
    async Task CheckAdvised()
    {
        int found = 0;
        foreach (TableRow row in suggestions.Rows)
        {
            if (Verdict((Suggestion)row.Tag).Rank != 0) continue;
            row.Checked = true;
            found++;
        }
        if (found == 0) await Tell("İşaretlenecek uygun öneri yok.");
    }

    void UncheckSuggestions()
    {
        foreach (TableRow row in suggestions.Rows) row.Checked = false;
    }

    async Task AddSuggested()
    {
        List<Suggestion> picked = Picked();
        if (picked.Count == 0)
        {
            await Tell("Önce önerilerden en az birini işaretle.");
            return;
        }
        // The scan has measured these folders already: its numbers go into the new rows, nothing is measured twice.
        await AddTargets(picked.Select(s => s.Path), measure: false);
        foreach (Suggestion s in picked)
        {
            if (Row(s.Path) is not { } row || row[4] != Unmeasured) continue;
            long saved = s.Logical - s.OnDisk;
            row[1] = Fmt.Bytes(s.Logical);
            row[2] = Native.PerFileSizes ? Fmt.Bytes(s.OnDisk) : "–";
            row[3] = saved > 0 && Native.PerFileSizes ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, s.Logical)})" : "–";
            row[4] = $"taramadan · tahmini ≈ {Fmt.Bytes(s.EstimatedGain)}";
        }
        UncheckSuggestions();
        FillSuggestions();
        tabs.SelectedIndex = 0;
    }

    /// <summary>Moves the ticked suggestions to Korunanlar: no run enters them and no scan offers them again.</summary>
    async Task ProtectSuggested()
    {
        List<string> paths = Picked().Select(s => s.Path).ToList();
        if (paths.Count == 0)
        {
            await Tell("Önce önerilerden en az birini işaretle.");
            return;
        }
        foreach (string path in paths)
        {
            if (!memory.Excluded.Contains(path, Platform.Paths)) memory.Excluded.Add(path);
            // A protected folder has no place in the compress list either.
            if (Row(path) is { } row) targets.Remove(row);
        }
        memory.Suggestions.RemoveAll(s => paths.Contains(s.Path, Platform.Paths));
        SaveTargets();
        FillProtected();
        FillSuggestions();
        scanStatus.Text = $"{paths.Count} klasör Korunanlar'a alındı.";
    }

    // ---------------------------------------------------------------- memory

    // Stands in for a node's children until the node is opened: a report is read only when someone looks at it.
    static readonly object Pending = new();

    TreeViewItem Node(string text, object? tag = null, IBrush? color = null, bool lazy = false)
    {
        var node = new TreeViewItem { Header = text, Tag = tag };
        if (color != null) node.Foreground = color;
        if (lazy)
        {
            node.Items.Add(new TreeViewItem { Tag = Pending });
            node.PropertyChanged += (_, e) =>
            {
                if (e.Property == TreeViewItem.IsExpandedProperty && node.IsExpanded) OpenNode(node);
            };
        }
        return node;
    }

    static IEnumerable<TreeViewItem> Children(TreeViewItem node) => node.Items.OfType<TreeViewItem>();

    /// <summary>One line per run, newest first; a run opens into its report. Runs that were open stay open.</summary>
    void FillHistory()
    {
        var open = history.Items.OfType<TreeViewItem>().Where(n => n.IsExpanded).SelectMany(n => (List<HistoryEntry>)n.Tag!).ToHashSet();
        List<List<HistoryEntry>> runs = memory.Runs();
        history.Items.Clear();
        foreach (List<HistoryEntry> run in Enumerable.Reverse(runs))
        {
            TreeViewItem node = Node(RunTitle(run), run, lazy: true);
            history.Items.Add(node);
            if (run.Any(open.Contains)) node.IsExpanded = true;
        }

        long net = memory.History.Sum(h => h.Before - h.After);
        HistoryEntry? last = memory.History.LastOrDefault(h => h.Action == "compress");
        historySummary.Text = runs.Count == 0
            ? "Bu bilgisayarda henüz işlem yapılmadı."
            : $"Bu bilgisayarda RomRedux'ün açtığı yer: {Approx}{Fmt.Bytes(net)} · {runs.Count} işlem · " +
              (last == null ? "henüz sıkıştırma yok" : $"son sıkıştırma: {Date(last.When)}");
        foreach (TableRow row in targets.Rows) row[5] = LastCompressed((string)row.Tag);
    }

    static string RunTitle(List<HistoryEntry> run)
    {
        bool compress = run[0].Action == "compress";
        long before = run.Sum(h => h.Before), after = run.Sum(h => h.After);
        int failed = run.Sum(h => h.Failed);
        var text = new StringBuilder(Date(run[^1].When));
        text.Append(compress ? $" · Sıkıştırma · {run[0].Algorithm}" : " · Geri açma");
        if (run.Any(h => h.Cancelled)) text.Append(" (yarım)");
        text.Append($" · {run.Count:N0} hedef · ");
        text.Append(compress ? $"kazanç {Approx}{Fmt.Bytes(before - after)}" : $"{Approx}{Fmt.Bytes(after - before)} geri doldu");
        text.Append($" · süre {Fmt.Duration(TimeSpan.FromSeconds(run.Sum(h => h.Seconds)))}");
        if (failed > 0) text.Append($" · {failed:N0} başarısız");
        return text.ToString();
    }

    static string EntryLine(HistoryEntry h)
    {
        bool compress = h.Action == "compress";
        var text = new StringBuilder($"{h.Path} · {Approx}{Fmt.Bytes(h.Before)} → {Fmt.Bytes(h.After)} · ");
        text.Append(compress ? $"kazanç {Fmt.Bytes(h.Before - h.After)}" : $"{Fmt.Bytes(h.After - h.Before)} geri doldu");
        text.Append($" · {h.Changed:N0} {(compress ? "sıkıştırıldı" : "geri açıldı")} · {h.Skipped:N0} atlandı");
        if (h.Failed > 0) text.Append($" · {h.Failed:N0} başarısız");
        return text.ToString();
    }

    void OpenNode(TreeViewItem node)
    {
        if (node.Items.Count != 1 || (node.Items[0] as TreeViewItem)?.Tag != Pending) return;
        node.Items.Clear();
        if (node.Tag is List<HistoryEntry> run)
        {
            FillRun(node, run);
        }
        else if (node.Tag is ValueTuple<string, List<Failure>> group)
        {
            // The files of one target: its own path is left off, the reason too when the head already names the only one.
            string prefix = group.Item1 + Path.DirectorySeparatorChar;
            bool oneReason = group.Item2.Select(f => f.Reason).Distinct().Count() == 1;
            foreach (Failure f in group.Item2)
                node.Items.Add(Node((f.Path.StartsWith(prefix, Native.PathComparison) ? f.Path[prefix.Length..] : f.Path) +
                    (oneReason ? "" : " · " + f.Reason)));
        }
    }

    /// <summary>The report of one run: totals, free space, the files it could not do and its targets one by one.</summary>
    void FillRun(TreeViewItem node, List<HistoryEntry> run)
    {
        bool compress = run[0].Action == "compress";
        long before = run.Sum(h => h.Before), after = run.Sum(h => h.After);
        int changed = run.Sum(h => h.Changed), skipped = run.Sum(h => h.Skipped), failed = run.Sum(h => h.Failed);
        RunReport? report = memory.LoadReport(run[0].Run);

        node.Items.Add(Node(compress
            ? $"Diskte: {Approx}{Fmt.Bytes(before)} → {Fmt.Bytes(after)} · kazanç {Fmt.Bytes(before - after)} ({Fmt.Percent(before - after, before)})"
            : $"Diskte: {Approx}{Fmt.Bytes(before)} → {Fmt.Bytes(after)} · {Fmt.Bytes(after - before)} geri doldu"));
        node.Items.Add(Node($"Dosyalar: {changed:N0} {(compress ? "sıkıştırıldı" : "geri açıldı")} · {skipped:N0} atlandı · {failed:N0} başarısız"));
        if (report != null)
        {
            foreach (var (drive, free, now) in report.Free)
                node.Items.Add(Node($"Boş alan ({DriveName(drive)}): {Fmt.Bytes(free)} → {Fmt.Bytes(now)}"));
            node.Items.Add(Node(report.Elevated ? "Yönetici olarak çalıştı." : "Yönetici olmadan çalıştı."));
        }
        if (failed > 0) node.Items.Add(FailureNode(run, report, failed));
        TreeViewItem list = Node($"Hedefler: {run.Count:N0}");
        foreach (HistoryEntry h in run) list.Items.Add(Node(EntryLine(h), h, h.Failed > 0 ? FailedColor : null));
        node.Items.Add(list);
    }

    TreeViewItem FailureNode(List<HistoryEntry> run, RunReport? report, int failed)
    {
        TreeViewItem node = Node($"Başarısız dosyalar: {failed:N0}", color: FailedColor);
        if (report == null)
        {
            // Without a report the history lines still say which target lost how many files; only the names are gone.
            node.Items.Add(Node(run[0].Run.Length == 0
                ? "Bu kayıt raporlardan önce yazıldı: dosyaların adı ve sebebi tutulmadı, yalnızca hangi hedefte kaç tane olduğu."
                : "Bu işlemin rapor dosyası bulunamadı: dosyaların adı ve sebebi yok, yalnızca hangi hedefte kaç tane olduğu."));
            foreach (HistoryEntry h in run.Where(h => h.Failed > 0).OrderByDescending(h => h.Failed))
                node.Items.Add(Node($"{h.Path} · {h.Failed:N0} dosya", h));
            return node;
        }
        // A target whose line was deleted from the run is no longer part of its report.
        var groups = report.Failed.Where(g => run.Any(h => Platform.Paths.Equals(h.Path, g.Target))).ToList();
        if (!report.Elevated && groups.Any(g => g.Files.Any(f => f.Reason == Engine.DeniedReason)))
            node.Items.Add(Node("Erişimi reddedilenler için: yönetici olarak yeniden başlat ve aynı klasörleri yeniden sıkıştır."));
        foreach (var group in groups)
        {
            string reasons = string.Join(", ", group.Files.GroupBy(f => f.Reason).OrderByDescending(r => r.Count()).Select(r => $"{r.Count():N0} {r.Key}"));
            node.Items.Add(Node($"{group.Target} · {reasons}", group, lazy: true));
        }
        return node;
    }

    /// <summary>The history lines the selection stands for: one target's, or the whole run's from any other line of it.</summary>
    List<HistoryEntry> PickedEntries()
    {
        for (Control? node = history.SelectedItem as TreeViewItem; node is TreeViewItem item; node = item.Parent as Control)
        {
            if (item.Tag is HistoryEntry one) return [one];
            if (item.Tag is List<HistoryEntry> run) return run;
        }
        return [];
    }

    async Task UndoFromHistory()
    {
        List<HistoryEntry> picked = PickedEntries();
        if (picked.Count == 0) return;
        List<string> paths = picked.Select(h => h.Path).Distinct(Platform.Paths).Where(p => Directory.Exists(p) || File.Exists(p)).ToList();
        if (paths.Count == 0)
        {
            await Tell("Bu yol artık yok.");
            return;
        }
        foreach (string path in paths.Where(p => Row(p) == null)) NewRow(path);
        SaveTargets();
        tabs.SelectedIndex = 0;
        await Decompress(paths);
    }

    async Task DeleteHistoryEntry()
    {
        List<HistoryEntry> picked = PickedEntries();
        if (picked.Count == 0) return;
        if (picked.Count > 1 && !await Ask($"Bu işlemin {picked.Count:N0} hedefinin kaydı ve raporu silinsin mi? Dosyalara dokunulmaz.")) return;
        string run = picked[0].Run;
        foreach (HistoryEntry h in picked) memory.History.Remove(h);
        if (!memory.History.Any(h => h.Run == run)) memory.DeleteReport(run);
        memory.Save();
        FillHistory();
    }

    async Task ClearHistory()
    {
        if (busy)
        {
            await Tell("Önce süren işlemin bitmesini bekle.");
            return;
        }
        if (memory.History.Count == 0)
        {
            await Tell("Geçmiş zaten boş.");
            return;
        }
        if (!await Ask("Bütün geçmiş ve raporlar silinsin mi? Liste, Korunanlar ve dosyalar olduğu gibi kalır; sıkışık dosyalar sıkışık kalır.")) return;
        int left = memory.ClearHistory();
        if (!memory.Save()) await Tell("Hafıza dosyası yazılamadı; geçmiş yalnızca bu oturumda silindi.");
        else if (left > 0) await Tell($"{left:N0} rapor dosyası silinemedi; kayıtlar silindi.");
        FillHistory();
    }

    void FillProtected()
    {
        excluded.Items.Clear();
        foreach (string path in Engine.BuiltInProtected) excluded.Items.Add(path + "   (sabit)");
        foreach (string path in memory.Excluded) excluded.Items.Add(path);
    }

    async Task AddProtected()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Hiç dokunulmayacak klasörü seç" });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } chosen) return;
        string path = Engine.Normalize(chosen);
        if (memory.Excluded.Contains(path, Platform.Paths)) return;
        memory.Excluded.Add(path);
        memory.Save();
        FillProtected();
    }

    void RemoveProtected()
    {
        int index = excluded.SelectedIndex - Engine.BuiltInProtected.Length;
        if (index < 0 || index >= memory.Excluded.Count) return;
        memory.Excluded.RemoveAt(index);
        memory.Save();
        FillProtected();
    }
}
