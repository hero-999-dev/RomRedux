using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace RomRedux;

/// <summary>The Windows window, tab for tab and word for word, in Avalonia.</summary>
sealed partial class MainWindow : Window
{
    const string AppTitle = "RomRedux";

    static IBrush Gray => Look.Gray;
    static IBrush Amber => Look.Warn;
    static IBrush FailedColor => Look.Bad;

    readonly string? memoryFile;
    readonly Memory memory;
    readonly bool elevated = Platform.Elevated;
    readonly DiskPanel disks = new();
    readonly TabControl tabs = new();
    readonly Table targets;
    readonly TreeView history = new() { SelectionMode = SelectionMode.Single };
    readonly Table suggestions;
    readonly Table excluded;
    // A reading under way goes on for the window that takes over.
    readonly CancellationTokenSource sizing;
    readonly HashSet<string> sizesAsked;
    MainWindow? heir;
    MainWindow Latest => heir?.Latest ?? this;
    readonly MethodList algorithm = new();
    Control methodPanel = null!;
    readonly ComboBox language = new() { MinWidth = 100, Margin = new Thickness(0, 0, 6, 6), VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox theme = new() { MinWidth = 80, Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
    readonly ProgressBar progress = new() { Height = 10, Minimum = 0, Maximum = 1000, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock progressText = Line();
    readonly TextBlock currentFile = Line();
    readonly TextBlock historySummary = Line();
    readonly TextBlock scanSummary = Line(bold: true);
    readonly TextBlock scanStatus = Line();
    readonly TextBlock pickSummary = Line(bold: true);
    readonly SelectionPreview preview;
    readonly CheckBox autoMeasure = new();
    readonly TextBlock readingNote = Line();
    Control readingOptions = null!;
    Activity activity = new();
    string recentCheck = "";
    readonly TextBlock selectedCount = new(), totalSize = new(), diskSize = new(), estimatedGain = new();
    readonly TextBlock diskShare = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 2) };
    readonly Panel layers = new();
    TourView? tour;
    Button scanButton = null!, guideButton = null!;
    Control welcome = null!, toolbar = null!, selectionBar = null!;
    Button measure = null!, compress = null!, decompress = null!, remove = null!, removeMissing = null!;
    readonly TextBox result = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 124 };
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly List<Button> idleButtons = [];
    readonly Button stop, stopScan, stopReview, pause;
    Button spaceReview = null!;
    bool reviewing;

    Engine? engine;
    CancellationTokenSource? cts;
    bool busy, scanning, measuring, closeWhenDone, asking;
    // A measurement changes no file and works from its own copy, so settings and the method stay open during it.
    bool Locked => busy && (!measuring || idle.Checking);

    // The suggestions' columns; a click on a head sorts by it, largest estimated gain first until then.
    static string[] SuggestTitles => [L.T("Klasör"), L.T("Boyut"), L.T("Sıkışabilir"), L.T("Tahmini kazanç"), L.T("Öneri")];
    int suggestSort = 3;
    bool suggestDescending = true;
    int ticks;

    public MainWindow() : this(null) { }

    public MainWindow(string? memoryFile) : this(memoryFile, null) { }

    /// <summary>With <paramref name="from"/>, the same work in a new window: another language has just been chosen there.</summary>
    MainWindow(string? memoryFile, MainWindow? from)
    {
        this.memoryFile = memoryFile;
        memory = from?.memory ?? Memory.Load(memoryFile);
        if (from == null && memoryFile == null && Autostart.Available && !Uninstall.Asked) RomRedux.Background.Unite(memory);
        if (memoryFile == null && from == null) FolderSizes.KeepBeside(memory);
        (sizing, sizesAsked) = from == null ? (new(), []) : (from.sizing, from.sizesAsked);
        preview = from?.preview ?? new SelectionPreview { Chosen = false };
        L.Use(memory.Language);
        targets = new Table(
            [L.T("Klasör / dosya"), L.T("Boyut"), L.T("Diskte"), L.T("Kazanç"), L.T("Durum"), L.T("Son sıkıştırma")],
            [0, 82, 94, 146, 150, 134], [false, true, true, true, false, false], checks: true, sortable: false);
        suggestions = new Table(SuggestTitles, [0, 86, 104, 158, 248],
            [false, true, true, true, false], checks: true, sortable: true);
        excluded = new Table([L.T("Klasör"), L.T("Diskte")], [0, 110], [false, true], checks: false, sortable: false);
        excluded.List.SelectionMode = SelectionMode.Single;
        Title = AppTitle + (elevated ? L.T(" (yönetici)") : "");
        Background = Look.Canvas;
        Foreground = Look.BarText;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = LoadIcon();

        stop = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        stopScan = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        stopReview = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        stopReview.IsVisible = false;
        pause = Btn(L.T("Duraklat"), TogglePause, idleOnly: false);
        stop.IsEnabled = stopScan.IsEnabled = stopReview.IsEnabled = pause.IsEnabled = false;
        scanStatus.Foreground = Gray;
        currentFile.Foreground = Gray;

        tabs.Items.Add(Page(L.T("Sıkıştır"), BuildCompressPage()));
        tabs.Items.Add(Page(L.T("Öneriler"), BuildSuggestPage()));
        tabs.Items.Add(Page(L.T("Hafıza"), BuildHistoryPage()));
        tabs.Items.Add(Page(L.T("Korunanlar"), BuildProtectedPage()));
        tabs.Items.Add(Page(L.T("Ayarlar"), BuildSettingsPage(from)));
        var diskStrip = new ScrollViewer
        {
            Content = disks, Margin = new Thickness(3, 0, 3, 6), MaxHeight = 90,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        SizeChanged += (_, e) =>
        {
            int rows = Math.Clamp((int)(e.NewSize.Height - 480) / 70, 1, 4);
            diskStrip.MaxHeight = rows * DiskPanel.RowHeight;
        };
        var root = Grid("Auto,Auto,Auto,Auto,*", diskStrip, BuildProtectionStrip(), BuildUpdateStrip(),
            BuildIdleStrip(), tabs);
        root.Margin = new Thickness(10);
        // The tour lies over the whole window.
        Content = layers;
        layers.Children.Add(FitScreen(root));

        foreach (string path in memory.Targets) NewRow(path);
        if (from != null) (suggestSort, suggestDescending) = (from.suggestSort, from.suggestDescending);
        FillSuggestions();
        FillHistory();
        FillProtected();
        RestoreMeasurements(from == null);
        ShowProtectionState();
        if (memory.NeedsReview) tabs.SelectedIndex = 3;
        progressText.Text = L.T("Hazır");
        if (from == null && Updater.JustUpdated)
            result.Text = L.F("RomRedux {0} sürümü açıldı.", Updater.CurrentText);
        if (from != null) TakeOver(from);
        RefreshSelection();
        if (memoryFile == null) Activated += (_, _) => _ = CheckMissing();
        tick.Tick += OnTick;
        Opened += (_, _) =>
        {
            if (from == null && memoryFile == null && !Updater.WindowReady()) { HandOver(); return; }
            disks.Reload();
            tick.Start();
            if (from == null && memoryFile == null)
            {
                // Confirm startup first. Never run recovery for an unconfirmed window or a test profile.
                using (var lease = BeginChecked())
                {
                    if (lease != null)
                    {
                        List<string> recovered = Platform.Recover(memory.CreateEngine());
                        if (recovered.Count > 0)
                            result.Text = L.T("Kurtarma sonuçları\n") + string.Join("\n", recovered);
                    }
                }
                if (Uninstall.Asked) { Dispatcher.UIThread.Post(() => _ = RemoveSelf()); return; }
                Uninstall.Stay(memory.ProfileFile);
                idleReady = true;
                if (Updater.CheckOnStartup) _ = CheckUpdate(manual: false);
                if (Updater.JustUpdated && !elevated && Autostart.Current()) RomRedux.Background.Start(RomRedux.Background.Argument);
                _ = MeasureAtStartup();
                Dispatcher.UIThread.Post(ShowFirstGuide);
            }
        };
        Closed += (_, _) => { if (memoryFile == null && staysOpen && !RomRedux.Background.Running(memory.ProfileFile)) RomRedux.Background.Start(RomRedux.Background.Argument); idleReady = false; idle.Reset(); tick.Stop(); if (heir == null) sizing.Cancel(); };
        Closing += OnClosing;
    }

    /// <summary>What the memory file does not hold: marks, figures, the open tab and the place of the window being replaced.</summary>
    void TakeOver(MainWindow from)
    {
        foreach (TableRow old in from.targets.Rows)
        {
            if (Row((string)old.Tag) is not { } row) continue;
            row.Checked = old.Checked;
            for (int i = 1; i <= 3; i++)
                if (row[i] == "–") row[i] = old[i];
        }
        foreach (var (path, status) in preview.ScanRows())
            if (Row(path) is { } row) SetStatus(row, status);
        var marked = from.suggestions.Checked.Select(r => ((Suggestion)r.Tag).Path).ToHashSet(Platform.Paths);
        foreach (TableRow row in suggestions.Rows) row.Checked = marked.Contains(((Suggestion)row.Tag).Path);
        chartPeriod.SelectedIndex = from.chartPeriod.SelectedIndex;
        chartMode.SelectedIndex = from.chartMode.SelectedIndex;
        if (from.offered is { } release)
        {
            ShowOffer(release);
            updateStrip.IsVisible = from.updateStrip.IsVisible;
        }
        tabs.SelectedIndex = from.tabs.SelectedIndex;
        idleReady = from.idleReady;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = from.Position;
        if (from.WindowState == WindowState.Normal) (Width, Height) = (from.Bounds.Width, from.Bounds.Height);
        else WindowState = from.WindowState;
    }

    /// <summary>The same window in the language just chosen. Nothing is read or started again.</summary>
    void Rebuild()
    {
        if (busy || !IsVisible) return;
        var next = new MainWindow(memoryFile, this);
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            && desktop.MainWindow == this) desktop.MainWindow = next;
        next.Show();
        heir = next;
        next.language.Focus();
        HandOver();
    }

    // ---------------------------------------------------------------- layout

    // Screens give physical pixels, whereas Avalonia lays out in device-independent units.
    // Leave room for the native title bar and frame when opening on a scaled laptop display.
    Control FitScreen(Grid root)
    {
        double width = 1040, height = 700;
        // Some X11 displays expose a screen without marking it as primary.
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { Scaling: > 0 } screen)
        {
            var area = screen.WorkingArea.Width > 0 && screen.WorkingArea.Height > 0 ? screen.WorkingArea : screen.Bounds;
            width = Math.Clamp(Math.Floor(area.Width / screen.Scaling) - 16, 320, width);
            height = Math.Clamp(Math.Floor(area.Height / screen.Scaling) - 48, 240, height);
        }
        MinWidth = Math.Min(860, width);
        MinHeight = Math.Min(580, height);
        Width = width;
        Height = height;
        if (width >= 860 && height >= 580) return root;

        // Only use an outer scroll viewer if the desktop itself is smaller than the normal minimum.
        var viewport = new ScrollViewer
        {
            Content = root,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        void Fit()
        {
            root.Width = Math.Max(860, viewport.Bounds.Width) - root.Margin.Left - root.Margin.Right;
            double minimum = 460 + (updateStrip.IsVisible ? updateStrip.Bounds.Height + 4 : 0) +
                (idleStrip.IsVisible ? idleStrip.Bounds.Height + 4 : 0) + (currentFile.IsVisible ? 22 : 0);
            root.Height = Math.Max(minimum, viewport.Bounds.Height) - root.Margin.Top - root.Margin.Bottom;
        }
        viewport.SizeChanged += (_, _) => Fit();
        updateStrip.SizeChanged += (_, _) => Fit();
        idleStrip.SizeChanged += (_, _) => Fit();
        idleStrip.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) Fit(); };
        updateStrip.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) Fit(); };
        currentFile.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) Fit(); };
        Fit();
        return viewport;
    }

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

    static TabItem Page(string title, Control content) => new()
    {
        Header = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold },
        Content = new Border { Background = Look.Surface, CornerRadius = new CornerRadius(10), Padding = new Thickness(8), Child = content },
    };

    static TextBlock Line(bool bold = false)
    {
        var line = new TextBlock
        {
            MinHeight = 22,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
            Padding = new Thickness(0, 3, 0, 0),
        };
        line.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) ToolTip.SetTip(line, line.Text);
        };
        return line;
    }

    static WrapPanel Bar() => new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };

    static TextBlock Text(string text, double bottom = 6) =>
        new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom) };

    Button Btn(string text, Action click, bool idleOnly = true, bool bold = false, bool primary = false)
    {
        var button = StyledButton(text, click, bold, primary);
        if (idleOnly) idleButtons.Add(button);
        return button;
    }

    static Button StyledButton(string text, Action click, bool bold = false, bool primary = false)
    {
        var button = new Button
        {
            Content = text,
            Padding = primary ? new Thickness(16, 4) : new Thickness(9, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 5, 5),
            FontWeight = bold || primary ? FontWeight.Bold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (primary) button.Classes.Add("accent");
        else
        {
            button.Background = Look.Surface;
            button.Foreground = Look.BarText;
            button.BorderBrush = Look.Line;
            button.BorderThickness = new Thickness(1);
        }
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A framed button like the update check. A click restarts with rights where that is possible, elsewhere it says how.</summary>
    Button BuildAdminStrip()
    {
        Button box = Platform.CanRestartAsAdmin
            ? Btn(L.T("Yönetici olarak aç: korumalı klasörler için"), RestartAsAdmin)
            : Btn(L.T("Yönetici değil: bazı dosyalar atlanır"), () => _ = Tell(Platform.AdminNote), idleOnly: false);
        string note = Platform.CanRestartAsAdmin ? Platform.AdminNote + "\n" + L.T("Yönetici olarak yeniden başlat") : Platform.AdminNote;
        ToolTip.SetTip(box, note);
        Avalonia.Automation.AutomationProperties.SetHelpText(box, note);
        box.IsVisible = !elevated;
        return box;
    }

    bool SaveProfile()
    {
        idle.Reset();
        bool saved = memory.Save();
        ShowProtectionState();
        return saved;
    }

    IDisposable? BeginChecked()
    {
        var lease = memory.BeginOperation();
        ShowProtectionState();
        return lease;
    }

    readonly WrapPanel protectionStrip = Bar();
    readonly TextBlock protectionText = new()
    {
        TextWrapping = TextWrapping.Wrap, MaxWidth = 535, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 8, 6), Foreground = Amber,
    };
    Button protectionAction = null!;

    Control BuildProtectionStrip()
    {
        protectionStrip.Children.Add(protectionText);
        protectionStrip.Children.Add(protectionAction = Btn("", () => _ = ReviewProtection()));
        protectionStrip.IsVisible = false;
        return protectionStrip;
    }

    void ShowProtectionState()
    {
        autoMeasure.IsEnabled = memory.CanProcess && !Locked;
        protectionText.Text = memory.Warning;
        protectionAction.Content = memory.NeedsReview ? L.T("Listeyi doğrula") : L.T("Yeniden dene");
        protectionAction.IsVisible = !memory.Unavailable && !memory.IsStale;
        protectionStrip.IsVisible = !memory.CanProcess;
        UpdateIdleStrip();
    }

    async Task ReviewProtection()
    {
        if (busy) return;
        if (memory.NeedsReview)
        {
            if (tabs.SelectedIndex != 3) { tabs.SelectedIndex = 3; return; }
            if (!await Ask(L.F("Korunanlar listesinde {0} özel klasör var. Bu listeyi kaydedip işlemlere devam etmek istiyor musun?", memory.Excluded.Count))) return;
            memory.ConfirmProtection();
        }
        else memory.Save();
        ShowProtectionState();
        FillProtected();
        FillSuggestions();
    }

    // ---------------------------------------------------------------- update

    static IBrush Blue => Look.Link;
    readonly WrapPanel updateStrip = Bar();
    readonly TextBlock updateText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 6), FontWeight = FontWeight.Bold, Foreground = Blue, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
    Release? offered;
    bool updating;

    Control BuildUpdateStrip()
    {
        updateStrip.Margin = new Thickness(3, 0, 3, 4);
        updateStrip.IsVisible = false;
        updateStrip.Children.Add(updateText);
        updateStrip.Children.Add(Btn(L.T("Güncelle"), () => _ = InstallUpdate()));
        updateStrip.Children.Add(Btn(L.T("Sürüm notları"), () => { if (offered != null) Updater.Open(offered.Page); }, idleOnly: false));
        updateStrip.Children.Add(Btn(L.T("Sonra"), () => updateStrip.IsVisible = false, idleOnly: false));
        return updateStrip;
    }

    /// <summary>The language and the theme, side by side: they name themselves. The guide is beside them, in sight without scrolling.</summary>
    Control BuildLook()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        void Put(string title, ComboBox box)
        {
            string name = title.TrimEnd(':');
            Avalonia.Automation.AutomationProperties.SetName(box, name);
            ToolTip.SetTip(box, name);
            bar.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(bar.Children.Count == 0 ? 0 : 8, 0, 6, 6) });
            bar.Children.Add(box);
        }
        language.ItemsSource = L.Languages.Select(l => l.Name).ToArray();
        language.SelectedIndex = Array.FindIndex(L.Languages, l => l.Code == L.Code);
        Chosen(language, ChangeLanguage);
        theme.ItemsSource = Look.Choices.Select(c => L.T(c.Name)).ToArray();
        theme.SelectedIndex = Math.Max(0, Array.FindIndex(Look.Choices, c => c.Code == memory.Theme));
        Chosen(theme, ChangeTheme);
        Put(L.T("Dil:"), language);
        Put(L.T("Tema:"), theme);
        Button guide = guideButton = StyledButton(Guide.Title, () => _ = GuideDialog().ShowDialog(this));
        guide.Margin = new Thickness(8, 0, 6, 6);
        bar.Children.Add(guide);
        bar.Children.Add(StyledButton(Tour.Start, StartTour));
        return bar;
    }

    /// <summary>The update check, the support page, the licences and the way out.</summary>
    Control BuildAbout()
    {
        Button check = Btn(L.T("Güncellemeye bak"), () => _ = CheckUpdate(manual: true), idleOnly: false);
        ToolTip.SetTip(check, $"RomRedux {Updater.CurrentText}\n{Updater.ReleasesPage}");
        Button support = StyledButton(L.T("Geliştiriciyi destekle"), () => Updater.Open(Updater.SupportPage));
        ToolTip.SetTip(support, Updater.SupportPage);
        var bar = new WrapPanel { Orientation = Orientation.Horizontal };
        bar.Children.AddRange([check, support,
            StyledButton(L.T("Lisanslar"), () => _ = ShowNotices()), Btn(Uninstall.Option, () => _ = RemoveSelf())]);
        return bar;
    }

    // Moving through the open list with the arrow keys chooses nothing yet.
    static void Chosen(ComboBox box, Action change)
    {
        box.SelectionChanged += (_, _) => { if (!box.IsDropDownOpen) change(); };
        box.DropDownClosed += (_, _) => change();
    }

    readonly SelectableTextBlock checkNote = new() { Foreground = Gray, TextWrapping = TextWrapping.Wrap };

    /// <summary>Kept and shown at once: the open window takes the new colours itself.</summary>
    void ChangeTheme()
    {
        if (theme.SelectedIndex < 0) return;
        string code = Look.Choices[theme.SelectedIndex].Code;
        if (code == memory.Theme) return;
        memory.Theme = code;
        SaveProfile();
        Application.Current!.RequestedThemeVariant = Look.Variant(code);
    }

    /// <summary>Kept and shown at once, in a new window that takes over from this one.</summary>
    void ChangeLanguage()
    {
        if (language.SelectedIndex < 0) return;
        string code = L.Languages[language.SelectedIndex].Code;
        if (code == L.Code && memory.Language is { Length: > 0 }) return;
        bool shown = code == L.Code;
        memory.Language = code;
        SaveProfile();
        // The box's own event is still running; its window can only go after it.
        if (!shown) Dispatcher.UIThread.Post(Rebuild);
    }

    /// <summary>A quiet check that could not finish says so beside the button, the limit with the hour it lifts.</summary>
    static string CheckFailed(Exception e) => e is UpdateLimitException { Again: { } again }
        ? L.F("GitHub şimdilik yeni soru kabul etmiyor; {0} sonra yeniden dene.", Fmt.When(again))
        : e is UpdateLimitException
            ? L.T("GitHub şimdilik yeni soru kabul etmiyor; bir saat sonra yeniden dene.")
            : L.T("Güncellemeye bakılamadı: GitHub'a ulaşılamadı.");

    /// <summary>One look at GitHub's latest release; quiet at start, it answers when the button asked.</summary>
    async Task CheckUpdate(bool manual)
    {
        if (updating) return;
        Release? latest;
        try
        {
            latest = await Updater.Latest();
            if (!IsVisible) return;
        }
        catch (UpdateLimitException e)
        {
            if (!IsVisible) return;
            checkNote.Text = CheckFailed(e);
            if (manual) await Tell(checkNote.Text);
            return;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (!IsVisible) return;
            checkNote.Text = CheckFailed(e);
            if (manual) await Tell(L.T("GitHub'a ulaşılamadı; internet bağlantısını sonra yeniden dene.\n\n") + e.Message);
            return;
        }
        checkNote.Text = "";
        if (latest == null || !Updater.IsNewer(latest))
        {
            updateStrip.IsVisible = false;
            if (manual) await Tell(L.F("GitHub'da RomRedux {0} sürümünden daha yeni bir sürüm yok.", Updater.CurrentText));
            return;
        }
        ShowOffer(latest);
    }

    void ShowOffer(Release release)
    {
        offered = release;
        updateText.Text = L.F("Yeni sürüm var: RomRedux {0} (bu kopya {1}).", release.Version.ToString(3), Updater.CurrentText);
        updateStrip.IsVisible = true;
    }

    public async Task InstallUpdate(bool askFirst = true)
    {
        if (offered is not { } release || updating) return;
        if (busy)
        {
            await Tell(L.T("Önce süren işlemin bitmesini bekle."));
            return;
        }
        if (Updater.CannotInstall(release) is { } why)
        {
            if (await Ask(why + L.T("\n\nİndirme sayfası tarayıcıda açılsın mı?"))) Updater.Open(release.Page);
            return;
        }
        if (askFirst && !await Ask(L.F("RomRedux {0} GitHub'dan indirilip kurulsun mu?\n\nUygulama kapanıp yeni sürümle yeniden açılır. Liste, hafıza ve Korunanlar olduğu gibi kalır; dosyalara dokunulmaz.", release.Version.ToString(3))))
            return;
        updating = true;
        SetBusy(true);
        progress.IsIndeterminate = false;
        string head = L.F("RomRedux {0} indiriliyor", release.Version.ToString(3));
        updateText.Text = progressText.Text = head + "…";
        var report = new Progress<double>(f =>
        {
            progress.Value = Math.Clamp(f * progress.Maximum, 0, progress.Maximum);
            updateText.Text = progressText.Text = $"{head} · {Fmt.Pct(f * 100)}";
        });
        // Saved before the swap too: the save's libraries are then loaded while the old exe is still in place.
        try
        {
            if (!SaveProfile()) throw new IOException(L.T("Hafıza kaydedilemedi. Güncelleme başlatılmadı."));
            await Updater.Install(release, report);
        }
        catch (Exception e) when (Updater.InstallError(e))
        {
            updating = false;
            SetBusy(false);
            progressText.Text = L.T("Hazır");
            updateText.Text = L.F("Yeni sürüm var: RomRedux {0} (bu kopya {1}).", release.Version.ToString(3), Updater.CurrentText);
            if (await Ask(L.T("Güncelleme tamamlanamadı.\n\n") + e.Message +
                L.T("\n\nİndirme sayfası tarayıcıda açılsın mı?"))) Updater.Open(release.Page);
            return;
        }
        updating = false;
        SetBusy(false);
        HandOver();
    }

    Control BuildWelcome()
    {
        using Stream stream = typeof(MainWindow).Assembly.GetManifestResourceStream("RomRedux.png")!;
        var cube = new Avalonia.Media.Imaging.Bitmap(stream);
        Closed += (_, _) => cube.Dispose();
        // Each way to begin says beside it when it is the right one.
        var ways = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto"),
            HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 640, Margin = new Thickness(0, 16, 0, 8),
        };
        void Way(int row, Button button, string when)
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Margin = new Thickness(0, 4, 12, 4);
            var text = new SelectableTextBlock { Text = when, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            Avalonia.Controls.Grid.SetRow(button, row);
            Avalonia.Controls.Grid.SetRow(text, row);
            Avalonia.Controls.Grid.SetColumn(text, 1);
            ways.Children.Add(button);
            ways.Children.Add(text);
        }
        Way(0, Btn(L.T("Bilgisayarı tara"), () => { tabs.SelectedIndex = 1; _ = RunScanAsync(); }, primary: true),
            L.T("Nereden başlayacağını bilmiyorsan bunu seç. Büyük klasörleri bulur ve ne kadar yer açacaklarını yazar."));
        Way(1, StyledButton(Tour.Name, StartTour), L.T("İlk kez kullanıyorsan bunu seç. Nereye basacağını pencerenin üzerinde sırayla gösterir."));
        var intro = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(12),
            Children =
            {
                new Image { Source = cube, Width = 48, Height = 48, Margin = new Thickness(0, 0, 0, 12) },
                new SelectableTextBlock
                {
                    Text = L.T("Ne kadar yer açabilirsin?"), FontWeight = FontWeight.Bold, FontSize = 22,
                    TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 8),
                },
                new SelectableTextBlock
                {
                    Text = L.T("Başlamak için birini seç. Klasör ve dosyaları buraya sürükleyebilirsin de."),
                    TextAlignment = TextAlignment.Center, Foreground = Gray, TextWrapping = TextWrapping.Wrap,
                },
                ways,
                new SelectableTextBlock
                {
                    Text = L.F("Ardından kazancı görür, yöntem seçer ve “{0}” düğmesine basarsın. O ana kadar hiçbir dosya değişmez.", L.T("Sıkıştır")),
                    TextAlignment = TextAlignment.Center, Foreground = Gray, TextWrapping = TextWrapping.Wrap,
                },
            },
        };
        return new ScrollViewer
        {
            Content = new Border
            {
                Background = Look.Soft, BorderBrush = Look.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Child = intro,
            },
            Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    static Grid Pair(Control left, Control right)
    {
        var strip = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Avalonia.Controls.Grid.SetColumn(right, 1);
        strip.Children.Add(left);
        strip.Children.Add(right);
        return strip;
    }

    Control BuildReadingOptions()
    {
        readingNote.Foreground = Gray;
        readingNote.TextAlignment = TextAlignment.Right;
        readingNote.VerticalAlignment = VerticalAlignment.Center;
        // The space the buttons beside it keep below themselves.
        return new Border { Child = readingNote, Margin = new Thickness(0, 0, 0, 6) };
    }

    CheckBox BuildAutoMeasure()
    {
        autoMeasure.Content = L.T("Açılışta ölç");
        autoMeasure.IsChecked = memory.MeasureOnStartup;
        autoMeasure.IsCheckedChanged += (_, _) =>
        {
            bool enabled = autoMeasure.IsChecked == true;
            if (enabled == memory.MeasureOnStartup) return;
            if (Locked || !memory.CanProcess) { autoMeasure.IsChecked = memory.MeasureOnStartup; return; }
            memory.MeasureOnStartup = enabled;
            if (!SaveProfile())
            {
                memory.MeasureOnStartup = !enabled;
                autoMeasure.IsChecked = !enabled;
            }
        };
        return autoMeasure;
    }

    Task MeasureAtStartup() => memory.MeasureOnStartup && memory.CanProcess
        ? RunAsync("measure", SelectionPreview.Restored(memory.Targets).Where(p => !preview.IsMissing(p)).ToList()) : Task.CompletedTask;

    void RestoreMeasurements(bool remember)
    {
        if (remember) preview.SetMissing(memory.Targets, SelectionPreview.FindMissing(memory.Targets));
        foreach (var (path, entry) in memory.LastReadings())
        {
            if (preview.IsMissing(path) || Row(path) is not { } row) continue;
            if (remember) preview.Restore(path, entry);
            ShowSaved(row, entry);
        }
        foreach (TableRow row in targets.Rows)
            if (preview.IsMissing((string)row.Tag)) SetStatus(row, Unmeasured);
    }

    void ShowSaved(TableRow row, Measurement entry)
    {
        long saved = entry.Size - entry.Disk;
        row[1] = Fmt.Bytes(entry.Size);
        row[2] = Native.PerFileSizes ? Fmt.Bytes(entry.Disk) : "–";
        row[3] = saved > 0 && Native.PerFileSizes ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, entry.Size)})" : "–";
        SetStatus(row, SelectionPreview.Status(entry));
    }

    Control BuildSelectionBar()
    {
        var metrics = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        void Value(string title, TextBlock value, string? hint = null)
        {
            value.FontWeight = FontWeight.Bold;
            var caption = new TextBlock { Text = title, Foreground = Gray };
            Avalonia.Automation.AutomationProperties.SetLabeledBy(value, caption);
            var pair = new StackPanel
            {
                Spacing = 2,
                Children = { caption, value },
            };
            if (hint != null)
            {
                ToolTip.SetTip(pair, hint);
                Avalonia.Automation.AutomationProperties.SetHelpText(value, hint);
            }
            metrics.Children.Add(pair);
        }
        Value(L.T("İşaretli"), selectedCount, SelectionPreview.CheckHint);
        Value(L.T("Toplam boyut"), totalSize, SelectionPreview.SizeHint);
        Value(L.T("Diskte"), diskSize, SelectionPreview.DiskHint);
        Value(L.T("Tahmini kazanç"), estimatedGain, SelectionPreview.GainHint);
        measure = Btn(L.T("Ölç"), () => _ = Start("measure"));
        decompress = Btn(L.T("Geri aç"), () => _ = Decompress(CheckedPaths()));
        compress = Btn(L.T("Sıkıştır"), () => _ = Start("compress"), primary: true);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { measure, decompress, compress, pause, stop },
        };
        diskShare.Foreground = Gray;
        ToolTip.SetTip(diskShare, SelectionPreview.ShareHint);
        var strip = new StackPanel { Children = { Pair(metrics, actions), diskShare } };
        return new Border
        {
            CornerRadius = new CornerRadius(8), Background = Look.Soft, Child = strip,
            Padding = new Thickness(10, 5, 5, 3), Margin = new Thickness(0, 4, 0, 0),
        };
    }

    Control BuildCompressPage()
    {
        var list = new WrapPanel { Orientation = Orientation.Horizontal };
        list.Children.Add(Btn(L.T("Klasör ekle"), () => _ = AddFolder()));
        list.Children.Add(Btn(L.T("Dosya ekle"), () => _ = AddFile()));
        list.Children.Add(remove = Btn(L.T("Listeden kaldır"), RemoveSelected));
        list.Children.Add(removeMissing = Btn(L.T("Bulunamayanları kaldır"), () => _ = RemoveMissing()));
        removeMissing.IsVisible = false;
        Button admin = BuildAdminStrip();
        list.Children.Add(admin);
        Avalonia.Automation.AutomationProperties.SetName(algorithm, L.T("Yöntem:").TrimEnd(':', ' '));
        foreach (var (_, label) in Platform.Algorithms) algorithm.Add(label);
        var options = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        int saved = Array.FindIndex(Platform.Algorithms, a => a.Value.ToString() == memory.Algorithm);
        preview.Method = Platform.Algorithms[Math.Max(0, saved)].Value;
        // No card is marked at the start: the method is the user's choice, not a default one.
        algorithm.SelectedIndex = preview.Chosen ? Math.Max(0, saved) : -1;
        void MethodChanged()
        {
            foreach (var (path, status) in preview.ScanRows())
                if (Row(path) is { } row) SetStatus(row, status);
            RefreshSelection();
            FillSuggestions();
            SaveProfile();
        }
#if LINUX
        Native.ZstdLevel = memory.ZstdLevel;
        var levelLabel = new TextBlock { Text = L.T("Seviye:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
        var level = new ComboBox { Name = "zstdLevel", IsEnabled = Native.LevelSupported };
        for (int i = 1; i <= Native.MaxZstdLevel; i++) level.Items.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        level.SelectedIndex = (memory.ZstdLevel is >= 1 and <= Native.MaxZstdLevel ? memory.ZstdLevel : Native.DefaultZstdLevel) - 1;
        string levelHint = Native.LevelSupported
            ? L.T("ZSTD seviyesi: yüksek seviye daha çok yer açar, daha yavaş sıkıştırır. Varsayılan 3.")
            : L.T("Seviye seçimi Linux 6.15 veya sonrasını ister; bu çekirdek 3. seviyeyi kullanır.");
        ToolTip.SetTip(level, levelHint);
        ToolTip.SetTip(levelLabel, levelHint);
        void ShowLevel() => levelLabel.IsVisible = level.IsVisible = preview.Chosen && Method == Algorithm.Zstd;
        level.SelectionChanged += (_, _) =>
        {
            if (level.SelectedIndex < 0) return;
            memory.ZstdLevel = Native.ZstdLevel = level.SelectedIndex + 1;
            MethodChanged();
        };
#endif
        algorithm.SelectionChanged += (_, _) =>
        {
            if (algorithm.SelectedIndex < 0) return;
            preview.Method = Platform.Algorithms[algorithm.SelectedIndex].Value;
            preview.Chosen = true;
            memory.Algorithm = Method.ToString();
#if LINUX
            ShowLevel();
#endif
            MethodChanged();
        };
#if LINUX
        options.Children.Add(levelLabel);
        options.Children.Add(level);
        ShowLevel();
#endif
        var methods = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 6) };
        Avalonia.Controls.Grid.SetColumn(options, 1);
        methods.Children.AddRange([algorithm, options]);
        methodPanel = methods;
        selectionBar = BuildSelectionBar();
        readingOptions = BuildReadingOptions();
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Avalonia.Controls.Grid.SetColumn(readingOptions, 1);
        tools.Children.AddRange([list, readingOptions]);
        toolbar = tools;
        // Without room for the note beside it, the reason on the administrator button stays in its tooltip only.
        string reason = (string)admin.Content!;
        void FitAdmin()
        {
            if (elevated || tools.Bounds.Width <= 0) return;
            admin.Content = reason;
            double need = 0;
            foreach (Control part in list.Children.Append(readingNote))
            {
                part.Measure(Size.Infinity);
                need += part.DesiredSize.Width;
                part.InvalidateMeasure();
            }
            if (need > tools.Bounds.Width) admin.Content = reason[..reason.IndexOf(':')].TrimEnd();
        }
        tools.SizeChanged += (_, _) => FitAdmin();
        readingNote.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) FitAdmin(); };
        targets.CheckChanged += RefreshSelection;
        targets.List.SelectionChanged += (_, _) => remove.IsEnabled = !busy && targets.List.SelectedIndex >= 0;

        welcome = BuildWelcome();
        var host = new Grid { Background = Brushes.Transparent, Children = { targets, welcome } };
        DragDrop.SetAllowDrop(host, true);
        host.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = !busy && Dropped(e) is { Count: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;
        });
        host.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (!busy && Dropped(e) is { Count: > 0 } paths) _ = AddTargets(paths);
        });

        currentFile.IsVisible = result.IsVisible = false;
        currentFile.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        currentFile.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) currentFile.IsVisible = !string.IsNullOrEmpty(currentFile.Text);
        };
        result.TextChanged += (_, _) => result.IsVisible = !string.IsNullOrEmpty(result.Text);
        var page = Grid("Auto,Auto,*,Auto,Auto,Auto,Auto,Auto", methodPanel, toolbar, host, selectionBar, progress, progressText, currentFile, result);
        page.SizeChanged += (_, e) =>
        {
            algorithm.Fit(e.NewSize.Height);
            result.Height = Math.Clamp(e.NewSize.Height - 390, 58, 124);
        };
        return page;
    }
    static List<string> Dropped(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];

    Control BuildSuggestPage()
    {
        // Allow long labels to flow to another line instead of clipping the final action.
        var scan = new StackPanel { Orientation = Orientation.Horizontal };
        var pick = new WrapPanel { Orientation = Orientation.Horizontal };
        var bar = new StackPanel { Children = { scan, pick } };
        scan.Children.Add(scanButton = Btn(L.T("Bilgisayarı tara"), () => _ = RunScanAsync(), bold: true));
        scan.Children.Add(stopScan);
        pick.Children.Add(Btn(L.T("Tüm önerilenleri seç"), () => _ = CheckAdvised()));
        pick.Children.Add(Btn(L.T("Seçimi temizle"), UncheckSuggestions));
        pick.Children.Add(Btn(L.T("İşaretlileri listeye ekle"), () => _ = AddSuggested()));
        pick.Children.Add(Btn(L.T("İşaretlileri korunanlara al"), () => _ = ProtectSuggested()));
        suggestions.HeadClicked += SortSuggestions;
        suggestions.CheckChanged += ShowPicked;
        return Grid("Auto,Auto,Auto,*,Auto,Auto", Text(Platform.ScanIntro), bar, scanSummary, suggestions, pickSummary, scanStatus);
    }

    readonly SavingsChart chart = new();
    readonly TextBlock chartCaption = Line(bold: true);
    readonly ComboBox chartPeriod = new() { MinWidth = 115 };
    readonly ComboBox chartMode = new() { MinWidth = 168 };
    Control chartBar = null!;
    ComboBox repeat = null!;

    void UpdateChart()
    {
        chartBar.IsVisible = memory.History.Count > 0;
        chart.Data.Update(memory.History, DateTime.Today, Math.Max(0, chartPeriod.SelectedIndex), chartMode.SelectedIndex == 1);
        chart.IsVisible = chart.Data.Points.Length > 0;
        chart.RefreshCaption();
    }

    Control BuildHistoryPage()
    {
        chartPeriod.ItemsSource = Savings.RangeNames;
        chartMode.ItemsSource = Savings.Modes;
        chartPeriod.SelectedIndex = 3;
        chartMode.SelectedIndex = 0;
        Avalonia.Automation.AutomationProperties.SetName(chartMode, L.T("Grafik"));
        Avalonia.Automation.AutomationProperties.SetName(chartPeriod, L.T("Dönem"));
        chartPeriod.SelectionChanged += (_, _) => UpdateChart();
        chartMode.SelectionChanged += (_, _) => UpdateChart();
        chart.Changed += () => chartCaption.Text = chart.Data.Caption;
        Avalonia.Automation.AutomationProperties.SetHelpText(chart, Savings.Instructions);
        ToolTip.SetTip(chart, Savings.Instructions);
        chartBar = Pair(chartCaption, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 0, 5),
            Children = { chartMode, chartPeriod },
        });
        var undo = new MenuItem { Header = L.T("Seçileni geri aç") };
        undo.Click += (_, _) => _ = UndoFromHistory();
        var menu = new ContextMenu { Items = { undo } };
        menu.Opening += (_, e) =>
        {
            e.Cancel = PickedEntries().Count == 0;
            undo.IsEnabled = !busy;
        };
        // A row stays picked only until the next click elsewhere. Buttons and boxes leave it alone, as they may be meant for it.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is not Visual spot ||
                spot.GetSelfAndVisualAncestors().Any(v => v is Button or ComboBox or MenuItem or Avalonia.Controls.Primitives.ScrollBar)) return;
            Visual? row = (Visual?)spot.FindAncestorOfType<ListBoxItem>(true) ?? spot.FindAncestorOfType<TreeViewItem>(true);
            foreach (Table table in new[] { targets, suggestions, excluded })
                if (row == null || !table.List.IsVisualAncestorOf(row)) table.List.UnselectAll();
            if (row == null || !history.IsVisualAncestorOf(row)) history.SelectedItem = null;
        }, RoutingStrategies.Tunnel);
        // A right click means the record under it; on empty space it means none.
        history.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(history).Properties.IsRightButtonPressed)
                history.SelectedItem = (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(true);
        }, RoutingStrategies.Tunnel);
        history.ContextMenu = menu;
        WrapPanel bar = Bar();
        bar.Margin = new Thickness(0, 6, 0, 0);
        bar.Children.Add(Btn(L.T("Kaydı sil"), () => _ = DeleteHistoryEntry()));
        bar.Children.Add(Btn(L.T("Geçmişi temizle"), () => _ = ClearHistory()));
        var review = spaceReview = Btn(SpaceReview.Title, () => _ = OpenReview());
        ToolTip.SetTip(review, SpaceReview.Hint);
        Avalonia.Automation.AutomationProperties.SetHelpText(review, SpaceReview.Hint);
        bar.Children.Add(review);
        bar.Children.Add(stopReview);
        return Grid("Auto,Auto,Auto,*,Auto", historySummary, chartBar, chart, history, bar);
    }

    Control BuildProtectedPage()
    {
        tabs.SelectionChanged += (_, _) => ReadProtectedSizes();
        WrapPanel bar = Bar();
        bar.Margin = new Thickness(0, 6, 0, 0);
        bar.Children.Add(Btn(L.T("Klasör ekle"), () => _ = AddProtected()));
        bar.Children.Add(Btn(L.T("Kaldır"), RemoveProtected));
        return Grid("Auto,*,Auto",
            Text(L.T("Bu klasörlere hiçbir işlem girmez; seçilen bir klasörün içinde olsalar bile atlanırlar. Sabit olanlar kaldırılamaz.")),
            excluded, bar);
    }

    readonly CheckBox background = new();

    /// <summary>What stays set, under the name of the page it belongs to. Each says in plain sight what it does.</summary>
    Control BuildSettingsPage(MainWindow? from)
    {
        var page = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        void Section(string title) => page.Children.Add(new TextBlock
        {
            Text = title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, page.Children.Count == 0 ? 2 : 12, 0, 4),
        });
        void Setting(Control control, string note)
        {
            control.Margin = new Thickness(0, 0, 0, 2);
            control.HorizontalAlignment = HorizontalAlignment.Left;
            Avalonia.Automation.AutomationProperties.SetHelpText(control, note);
            TextBlock text = Text(note, 8);
            text.Foreground = Gray;
            page.Children.AddRange([control, text]);
        }

        background.Content = RomRedux.Background.Option;
        background.IsChecked = from == null ? Autostart.Current() : from.background.IsChecked;
        background.IsCheckedChanged += (_, _) => _ = SetBackground(background.IsChecked == true);
        repeat = new ComboBox
        {
            // Asking the system's scheduler can start a program; the window being replaced already knows.
            ItemsSource = Schedule.Choices, SelectedIndex = from?.repeat.SelectedIndex ?? (int)Schedule.Current(),
        };
        repeat.SelectionChanged += (_, _) => _ = SetRepeat(repeat);
        Avalonia.Automation.AutomationProperties.SetName(repeat, L.T("Yeniden sıkıştır"));

        Section(L.T("Genel"));
        page.Children.Add(BuildLook());
        if (Autostart.Available) Setting(background, RomRedux.Background.Hint);
        Section(L.T("Sıkıştır"));
        Setting(BuildAutoMeasure(), SelectionPreview.AutoHint);
        Section(L.T("Hafıza"));
        Setting(BuildIdleOption(), IdleSavings.Hint);
        Setting(repeat, Recompress.Hint);
        Section(FileKinds.Title);
        TextBlock lead = Text(FileKinds.Lead, 8);
        lead.Foreground = Gray;
        page.Children.Add(lead);
        // What is compressed on the left, what is not on the right, each in a frame of its own.
        Border Kinds(string title, string list, int column)
        {
            TextBlock head = Text(title, 4), words = Text(list, 0);
            head.FontWeight = FontWeight.SemiBold;
            words.Foreground = Gray;
            var frame = new Border
            {
                BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10),
                Child = new StackPanel { Children = { head, words } },
            };
            Avalonia.Controls.Grid.SetColumn(frame, column);
            return frame;
        }
        page.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,10,*"), Margin = new Thickness(0, 0, 0, 8),
            Children = { Kinds("✓ " + FileKinds.Yes, FileKinds.YesList, 0), Kinds("✕ " + FileKinds.No, FileKinds.NoList, 2) },
        });
        // Always last: the update check, the support page, the licences and the way out.
        Section($"RomRedux {Updater.CurrentText}");
        page.Children.AddRange([BuildAbout(), checkNote]);
        return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    bool settingBackground;

    async Task SetBackground(bool on)
    {
        if (settingBackground) return;
        string? why = Autostart.Set(on);
        if (why == null)
        {
            // Started from here it would inherit administrator rights, which it must not have. Then the next sign-in starts it.
            if (on && !elevated) RomRedux.Background.Start(RomRedux.Background.Argument);
            return;
        }
        settingBackground = true;
        background.IsChecked = Autostart.Current();
        settingBackground = false;
        await Tell(RomRedux.Background.Failed + why);
    }

    // The pixel cube, drawn by tools\Make-Icon.ps1.
    internal static WindowIcon LoadIcon()
    {
        using Stream stream = typeof(MainWindow).Assembly.GetManifestResourceStream("RomRedux.png")!;
        return new WindowIcon(stream);
    }

    // ---------------------------------------------------------------- window

    bool replaced, staysOpen;

    /// <summary>Closes for another window that takes over; only the user's own closing leaves the copy beside the clock.</summary>
    void HandOver()
    {
        replaced = true;
        Close();
    }

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // Under sudo the copy would inherit administrator rights, which it must not have.
        staysOpen = background.IsChecked == true && !replaced && !elevated && e.CloseReason == WindowCloseReason.WindowClosing;
        if (!busy) return;
        e.Cancel = true;
        if (idle.Checking) { closeWhenDone = true; idle.Cancel(); return; }
        if (updating || closeWhenDone || asking) return;
        asking = true;
        Dispatcher.UIThread.Post(async () =>
        {
            bool yes = await Ask(L.T("İşlem sürüyor. Durdurulup kapatılsın mı?\n\nBiten dosyalar olduğu gibi kalır, yarım dosya olmaz."));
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
        if (Platform.RestartAsAdmin()) HandOver();
    }

    /// <summary>
    /// Removes RomRedux from this computer after one question. Until the other copies have ended and the rights are there
    /// nothing is deleted; after that the program ends without another word to its memory.
    /// </summary>
    async Task RemoveSelf()
    {
        if (busy) return;
        if (!Uninstall.Confirmed && !await Ask(Uninstall.Question(memory.ProfileFile)))
        {
            if (Uninstall.Asked) HandOver();
            return;
        }
        if (busy) return;
        var place = Uninstall.Here(memory.ProfileFile);
        engine = null;
        idle.Reset();
        updating = true; // the window cannot be closed half way
        SetBusy(true);
        stop.IsEnabled = stopScan.IsEnabled = stopReview.IsEnabled = false;
        progressText.Text = Uninstall.Working;
        string? why = await Task.Run(() => Uninstall.CloseOthers(place));
        if (why == null && await Task.Run(() => Uninstall.NeedsAdmin(place, elevated)))
        {
            if (Platform.RestartAsAdmin(Uninstall.Argument, Uninstall.ConfirmedArgument))
            {
                Autostart.Forget(); // an administrator may be another user
                Environment.Exit(0);
            }
            why = Uninstall.Refused;
        }
        if (why != null)
        {
            Uninstall.Stay(memory.ProfileFile);
            updating = false;
            SetBusy(false);
            progressText.Text = L.T("Hazır");
            await Tell(why);
            if (Uninstall.Asked) HandOver();
            return;
        }
        List<string> left = await Task.Run(() => Uninstall.Remove(place));
        await Tell(Uninstall.Finished(left, place));
        if (!Uninstall.Finish(place)) await Tell(Uninstall.ByHand(place));
        Environment.Exit(0);
    }

    Algorithm Method => preview.Method;

    void OnTick(object? sender, EventArgs e)
    {
        if (++ticks % 25 == 0)
        {
            disks.Reload();
            if (idleReady && !busy) _ = CheckIdleAsync();
        }
        if (!busy || engine is not { } eng) return;
        pause.IsEnabled = eng.CanPause && stop.IsEnabled;
        var state = activity.Read(eng);
        progress.IsIndeterminate = !state.PerMille.HasValue;
        if (state.PerMille is int value) progress.Value = value;
        progressText.Text = state.Summary;
        if (reviewing) historySummary.Text = state.Summary;
        currentFile.Text = state.Detail;
        if (scanning) scanStatus.Text = state.Summary + " · " + state.Detail;
    }

    // ---------------------------------------------------------------- the list

    static string Unmeasured => L.T("ölçülmedi");

    // Where the system tells no file's own compressed size, the sizes come from the disk's free space.
    static string Approx => Native.PerFileSizes ? "" : "≈ ";

    TableRow NewRow(string path) => targets.Add(path, [path, "–", "–", "–", Unmeasured, LastCompressed(path)], isChecked: true);

    /// <summary>When the path was last compressed, as the list shows it; opened back since then, it says so.</summary>
    string LastCompressed(string path)
    {
        HistoryEntry? last = memory.History.LastOrDefault(h => Platform.Paths.Equals(h.Path, path));
        return last == null ? "–" : last.Action == "compress" ? Date(last.When) : L.T("geri açıldı");
    }

    static string Date(DateTime when) => Fmt.When(when);

    TableRow? Row(string path) => targets.Rows.FirstOrDefault(r => Platform.Paths.Equals((string)r.Tag, path));

    /// <summary>A target that is not there says so, whatever was last known about it.</summary>
    void SetStatus(TableRow row, string status)
    {
        bool gone = preview.IsMissing((string)row.Tag);
        row[4] = gone ? SelectionPreview.NotFound : status;
        row.Dimmed = gone;
    }

    List<string> CheckedPaths() => targets.Checked.Select(r => (string)r.Tag).Where(p => !preview.IsMissing(p)).ToList();

    void RefreshSelection()
    {
        bool any = targets.Rows.Count != 0;
        welcome.IsVisible = !any;
        targets.IsVisible = remove.IsVisible = methodPanel.IsVisible = any; // the buttons that add stay above the empty list too
        selectionBar.IsVisible = any || busy && !scanning && !updating;
        var paths = CheckedPaths();
        disks.Prioritize(paths);
        readingOptions.IsVisible = any && !busy;
        readingNote.Text = paths.Count == 0 ? "" : preview.LeftOutNote(paths) ?? (preview.IncludesHistory(paths) ? SelectionPreview.SavedHint : recentCheck);
        (selectedCount.Text, totalSize.Text, estimatedGain.Text) = preview.Summary(paths, targets.Rows.Count, measuring);
        ShowDiskShare(paths);
        algorithm.Show(i => preview.Estimate(paths, measuring, Platform.Algorithms[i].Value));
        remove.IsEnabled = !busy && targets.List.SelectedIndex >= 0;
        removeMissing.IsVisible = preview.Missing > 0;
        removeMissing.IsEnabled = !busy;
        measure.IsEnabled = compress.IsEnabled = decompress.IsEnabled = !busy && paths.Count > 0;
        measure.IsVisible = compress.IsVisible = decompress.IsVisible = !busy;
        pause.IsVisible = busy && !scanning && !updating && !idle.Checking;
        stop.IsVisible = busy && !updating;
        progress.IsVisible = progressText.IsVisible = busy;
    }

    /// <summary>Accounts for the whole drive under the totals. The protected folders are read only once this can be shown.</summary>
    void ShowDiskShare(List<string> paths)
    {
        diskSize.Text = preview.DiskText(paths);
        string share = busy ? "" : preview.DiskShare(paths, Shielded);
        // Under the totals there is a whole line for it; beside the count there is none.
        string note = string.Join('\n', new[] { busy ? null : preview.MissingNote, share }.Where(s => !string.IsNullOrEmpty(s)));
        diskShare.Text = note;
        diskShare.IsVisible = note.Length != 0;
        if (share.Length != 0) ReadSizes(FolderSizes.Unread(Shielded));
    }

    string[] Shielded => [.. memory.Excluded, .. Engine.BuiltInProtected];

    void InvalidateReadings(IEnumerable<string> paths)
    {
        recentCheck = "";
        foreach (TableRow row in targets.Rows)
        {
            string path = (string)row.Tag;
            if (!paths.Any(p => SelectionPreview.Overlap(path, p))) continue;
            preview.Forget(path);
            row[1] = row[2] = row[3] = "–";
            SetStatus(row, Unmeasured);
        }
        RefreshSelection();
    }

    bool SaveTargets()
    {
        memory.Targets = targets.Rows.Select(r => (string)r.Tag).ToList();
        RefreshSelection();
        return SaveProfile();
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
            if (Platform.Refusal(path, memory.CreateEngine()) is { } why)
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
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Sıkıştırılacak klasörleri seç"), AllowMultiple = true });
        await AddTargets(picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    async Task AddFile()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L.T("Sıkıştırılacak dosyaları seç"), AllowMultiple = true });
        await AddTargets(picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    bool looking;

    /// <summary>Looks, off the window's thread, which targets have gone or come back, and shows it.</summary>
    async Task CheckMissing()
    {
        if (busy || looking) return;
        looking = true;
        try
        {
            List<string> paths = targets.Rows.Select(r => (string)r.Tag).ToList();
            List<string> gone = await Task.Run(() => SelectionPreview.FindMissing(paths));
            if (busy || heir != null) return;
            List<string> changed = preview.SetMissing(paths.Where(p => Row(p) != null).ToList(), gone);
            if (changed.Count == 0) return;
            var saved = memory.LastReadings().ToList();
            foreach (string path in changed)
            {
                if (Row(path) is not { } row) continue;
                row[1] = row[2] = row[3] = "–";
                SetStatus(row, Unmeasured);
                if (!preview.IsMissing(path) && saved.FirstOrDefault(s => SelectionPreview.Same(s.Path, path)) is { Path: not null } entry)
                {
                    preview.Restore(path, entry.Reading);
                    ShowSaved(row, entry.Reading);
                }
            }
            RefreshSelection();
        }
        finally { looking = false; }
    }

    /// <summary>Takes the targets that are not there out of the list. Their history stays.</summary>
    async Task RemoveMissing()
    {
        await CheckMissing();
        if (busy || heir != null) return;
        foreach (TableRow row in targets.Rows.Where(r => preview.IsMissing((string)r.Tag)).ToList())
        {
            preview.Drop((string)row.Tag);
            targets.Remove(row);
        }
        if (targets.Rows.Count == 0) result.Text = "";
        SaveTargets();
        FillSuggestions();
    }

    void RemoveSelected()
    {
        List<TableRow> rows = targets.Selected;
        if (rows.Count == 0) return;
        foreach (TableRow row in rows)
        {
            preview.Drop((string)row.Tag);
            targets.Remove(row);
        }
        if (targets.Rows.Count == 0) result.Text = "";
        SaveTargets();
        FillSuggestions();
    }

    // ---------------------------------------------------------------- runs

    async Task Start(string action)
    {
        List<string> paths = CheckedPaths();
        if (paths.Count == 0)
        {
            await Tell(L.T("Önce listeden en az bir klasör ya da dosya işaretle."));
            return;
        }
        if (action == "compress" && !preview.Chosen) { await Tell(SelectionPreview.ChooseFirst); return; }
        if (action == "compress" && preview.CompressQuestion(paths) is string question && !await Ask(question)) return;
        await RunAsync(action, paths);
    }

    async Task Decompress(IReadOnlyList<string> paths)
    {
        paths = SelectionPreview.Roots(paths);
        if (paths.Count == 0)
        {
            await Tell(L.T("Önce listeden en az bir klasör ya da dosya işaretle."));
            return;
        }
        if (!await Ask(L.F("{0} hedef sıkıştırılmamış haline döndürülecek ve disk yeniden dolacak. Devam edilsin mi?", paths.Count))) return;
        await RunAsync("decompress", paths);
    }

    void StopRun()
    {
        idle.Cancel();
        cts?.Cancel();
        stop.IsEnabled = stopScan.IsEnabled = stopReview.IsEnabled = pause.IsEnabled = false;
    }

    /// <summary>Pauses a measurement, compress or decompress run after the files in hand, or lets it go on.</summary>
    void TogglePause()
    {
        if (engine is not { } eng || !busy) return;
        if (eng.Paused) eng.Resume(); else eng.Pause();
        pause.Content = eng.Paused ? L.T("Devam et") : L.T("Duraklat");
        OnTick(null, EventArgs.Empty);
    }

    void SetBusy(bool on)
    {
        busy = on;
        UpdateIdleStrip();
        autoMeasure.IsEnabled = !Locked && memory.CanProcess;
        if (on) activity = new Activity(); else Ram.Release();
        foreach (Button button in idleButtons) button.IsEnabled = !on;
        algorithm.IsEnabled = !Locked;
        language.IsEnabled = !on;
        foreach (TableRow row in targets.Rows) row.CheckEnabled = !on || measuring;
        stop.IsEnabled = stopScan.IsEnabled = stopReview.IsEnabled = on;
        pause.IsEnabled = false;
        pause.Content = L.T("Duraklat");
        progress.IsIndeterminate = on;
        if (on) progress.Value = 0; else currentFile.Text = "";
        if (!on) measuring = false;
        RefreshSelection();
        if (!on && memoryFile == null) _ = CheckMissing();
    }

    static string RunningWarning(List<string> running) =>
        L.F("Bu klasörlerden çalışan program var: {0}{1}.\n\nAçık bir programın dosyaları \"kullanımda\" diye atlanır, hiçbiri bozulmaz; ama en çok yeri programı kapatıp sonra başlatmak açar. Yine de şimdi başlansın mı?", string.Join(", ", running.Take(8)), (running.Count > 8 ? L.F(" ve {0} tane daha", running.Count - 8) : ""));

    Task RunAsync(string action, IReadOnlyList<string> paths) => RunCore(action, paths, null);

    Task RunCore(string action, IReadOnlyList<string> paths, IReadOnlyList<IdleOffer>? approved) =>
        RunChecked(action, paths, approved, null);

    async Task RunChecked(string action, IReadOnlyList<string> paths, IReadOnlyList<IdleOffer>? approved,
        IReadOnlyList<RepeatApproval>? repeated)
    {
        if (busy || paths.Count == 0) return;
        using var lease = BeginChecked();
        if (lease == null) return;
        if (approved != null && (action != "compress" || !paths.SequenceEqual(approved.Select(a => a.Path)) ||
            !IdleOffer.StillListed(memory, approved))) { await Tell(IdleOffer.Changed); return; }
        if (repeated != null && (action != "compress" || !paths.SequenceEqual(repeated.Select(a => a.Path))))
        { await Tell(IdleOffer.Changed); return; }
        measuring = action == "measure";
        if (!measuring) paths = SelectionPreview.Roots(paths);
        // Busy from the first moment: the look for running programs takes a while and a second click must wait for it.
        SetBusy(true);
        cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        if (!measuring)
        {
            var running = await Task.Run(() => Engine.RunningFrom(paths));
            if (token.IsCancellationRequested || running.Count > 0 && !await Ask(RunningWarning(running)))
            {
                cts.Dispose();
                cts = null;
                SetBusy(false);
                if (closeWhenDone) Close();
                return;
            }
        }
        Engine eng = engine = memory.CreateEngine();
        Algorithm method = Method;
        // Read before the run clears it. A folder that changed or is repeated has only an older estimate.
        var expected = action == "compress" && approved == null && repeated == null ? preview.Expected(paths, method) : [];
        if (measuring)
        {
            recentCheck = "";
            preview.StartMeasurement(paths);
            RefreshSelection();
        }
        var previous = measuring ? memory.PreviousReadings : null;
        progressText.Text = L.T("Taranıyor");
        Dictionary<string, long> freeBefore = measuring ? [] : paths.Select(Native.VolumeOf).Distinct(Platform.Paths).ToDictionary(d => d, FreeOf, Platform.Paths);
        foreach (string path in paths)
        {
            if (Row(path) is { } row) SetStatus(row, action == "measure" ? L.T("ölçülüyor…") : L.T("işleniyor…"));
        }

        var watch = Stopwatch.StartNew();
        List<TargetResult>? results = null;
        string? problem = null;
        try
        {
            results = await Task.Run(() => action switch
            {
                "compress" when approved != null => eng.CompressReviewed(memory, approved, method, token),
                "compress" when repeated != null => eng.CompressRepeated(memory, repeated, method, token),
                "compress" => eng.Compress(paths, method, token),
                "decompress" => eng.Decompress(paths, token, preview: true),
                _ => eng.PreviewSelection(paths, token, previous!),
            });
        }
        catch (OperationCanceledException)
        {
            problem = L.T("Durduruldu; hiçbir dosyaya dokunulmadı.");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            problem = e.Message;
        }
        watch.Stop();
        TimeSpan took = watch.Elapsed - eng.PausedTime;
        // A copy a crash of the window would have left is cleared now, not at the next start.
        List<string> recovered = action == "measure" ? [] : Platform.Recover(memory.CreateEngine());

        if (results != null)
        {
            if (!measuring)
            {
                memory.ForgetReadings();
                InvalidateReadings(paths);
            }
            else if (!token.IsCancellationRequested)
            {
                int reused = results.Count(r => r.ReusedEstimate);
                recentCheck = reused > 0 ? L.F("Son ölçüm · {0:N0} hedefte değişiklik yok, önceki tahmin kullanıldı.", reused) : "";
                if (memory.RememberReadings(results)) SaveProfile();
            }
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
                var kept = results.Where(r => !r.Missed(action == "compress")).ToList();
                string run = kept.Count == 0 ? "" : memory.SaveReport(now, action, report);
                foreach (TargetResult r in kept)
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
                        LogicalBytes = r.Unavailable ? null : r.Logical,
                        PackedFiles = r.PackedAfter(action == "compress"),
                        Estimated = expected.TryGetValue(r.Path, out long promised) ? promised : null,
                        Scope = r.Scope ?? "",
                        TargetKey = r.TargetKey,
                        RestoredObject = r.RestoredObject,
                        Repeated = repeated != null || approved != null,
                        Files = r.Files,
                        Changed = r.Changed,
                        Skipped = r.Skipped,
                        Failed = r.Failed,
                        Busy = r.Busy,
                        Seconds = Math.Round(took.TotalSeconds / results.Count, 1),
                        Cancelled = eng.Cancelled,
                    });
                }
                // A compressed folder is no longer a candidate; its estimate would only mislead.
                if (action == "compress" && !eng.Cancelled)
                    memory.Suggestions.RemoveAll(s => paths.Contains(s.Path, Platform.Paths));
                if (approved != null) PostponeIdle();
                SaveProfile();
                FillHistory();
                FillSuggestions();
                result.Text = Summary(action, results, eng, took, report,
                    SelectionPreview.EstimateNote(memory.History.TakeLast(kept.Count).ToList()));
            }
        }
        else
        {
            foreach (string path in paths)
            {
                if (Row(path) is { } row) SetStatus(row, L.T("yapılmadı"));
            }
            result.Text = problem;
        }
        if (recovered.Count > 0) result.Text += "\n" + L.T("Kurtarma sonuçları\n") + string.Join("\n", recovered);

        SetBusy(false);
        if (approved != null && !memory.CanProcess) ShowProtectionState();
        progress.Value = results != null && !eng.Cancelled ? progress.Maximum : 0;
        progressText.Text = results == null || eng.Cancelled ? L.T("Durdu") : action == "measure" ? L.T("Ölçüldü") : L.T("Bitti");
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

    /// <summary>The tour by itself, once: at the first start of a new copy, or of the first version that has it.</summary>
    void ShowFirstGuide()
    {
        if (!IsVisible || memory.GuideShown || !memory.CanProcess) return;
        memory.GuideShown = true;
        SaveProfile();
        tabs.SelectedIndex = 0;
        StartTour();
    }

    void StartTour()
    {
        if (tour != null) return;
        int page = tabs.SelectedIndex;
        tour = new TourView(step => tabs.SelectedIndex = step.Tab, spot => spot switch
        {
            Tour.Spot.Disks => disks.FindAncestorOfType<ScrollViewer>(),
            Tour.Spot.Scan => scanButton,
            Tour.Spot.Work => welcome.IsVisible ? welcome : targets,
            Tour.Spot.History or Tour.Spot.Protected => tabs,
            Tour.Spot.Guide => guideButton.Parent as Control,
            _ => null,
        }, () =>
        {
            layers.Children.Remove(tour!);
            tour = null;
            tabs.SelectedIndex = page;
            tabs.Focus();
        });
        layers.Children.Add(tour);
    }

    Window GuideDialog()
    {
        var sections = Guide.Sections(memory.ProfileFile);
        var box = new Window
        {
            Title = Guide.Title, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp(ClientSize.Width, 480, 780), Height = Math.Clamp(ClientSize.Height, 290, 560),
            MinWidth = 480, MinHeight = 290, Background = Look.Surface,
        };
        var list = new ListBox { ItemsSource = sections.Select(s => s.Title).ToList(), Margin = new Thickness(0, 0, 12, 0), Background = Look.Surface };
        Avalonia.Automation.AutomationProperties.SetName(list, Guide.Contents);
        var title = new SelectableTextBlock { FontWeight = FontWeight.Bold, FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var text = new TextBox { TextWrapping = TextWrapping.Wrap, IsReadOnly = true, AcceptsReturn = true,
            BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch };
        ScrollViewer.SetVerticalScrollBarVisibility(text, ScrollBarVisibility.Auto);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            title.Text = sections[list.SelectedIndex].Title;
            text.Text = sections[list.SelectedIndex].Text;
            text.CaretIndex = 0;
            Avalonia.Automation.AutomationProperties.SetName(text, title.Text);
        };
        list.SelectedIndex = 0;
        var close = StyledButton(L.T("Kapat"), () => box.Close());
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 10, 0, 0);
        var halves = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*") };
        Grid page = Grid("Auto,*", title, text);
        Avalonia.Controls.Grid.SetColumn(page, 1);
        halves.Children.Add(list);
        halves.Children.Add(page);
        var layout = Grid("*,Auto", halves, close);
        layout.Margin = new Thickness(12);
        box.Content = layout;
        return box;
    }

    Task ShowNotices()
    {
        var text = new TextBox
        {
            Text = Updater.Notices(), TextWrapping = TextWrapping.Wrap, IsReadOnly = true, AcceptsReturn = true,
            BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(12),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(text, ScrollBarVisibility.Auto);
        Avalonia.Automation.AutomationProperties.SetName(text, L.T("Lisanslar"));
        return new Window
        {
            Title = L.T("Lisanslar"), ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp(ClientSize.Width, 400, 780), Height = Math.Clamp(ClientSize.Height, 290, 560),
            MinWidth = 400, MinHeight = 290, Background = Look.Surface, Content = text,
        }.ShowDialog(this);
    }

    Window ReviewDialog(SpaceReview review, LastReview? last = null)
    {
        var box = new Window
        {
            Title = SpaceReview.Title, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp(ClientSize.Width, 400, 780), Height = Math.Clamp(ClientSize.Height, 290, 560),
            MinWidth = 400, MinHeight = 290, Background = Look.Surface,
        };
        static TextBox Reading(string value, string label)
        {
            var field = new TextBox { Text = value, TextWrapping = TextWrapping.Wrap, IsReadOnly = true,
                AcceptsReturn = true, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch };
            ScrollViewer.SetVerticalScrollBarVisibility(field, ScrollBarVisibility.Auto);
            Avalonia.Automation.AutomationProperties.SetName(field, label);
            return field;
        }
        var headline = new SelectableTextBlock { Text = review.Headline, FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var age = new SelectableTextBlock { Text = last?.Status ?? "", Foreground = Gray, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6), IsVisible = last != null };
        WrapPanel looks = Bar();
        looks.Margin = new Thickness(0, 0, 0, 10);
        looks.IsVisible = last != null;
        if (last != null)
        {
            box.MinHeight = 380;
            var some = Btn(LastReview.CheckChanged(last.Changed.Count), () => box.Close(ReviewAnswer.Changed), idleOnly: false);
            some.IsVisible = last.Changed.Count > 0;
            looks.Children.Add(some);
            looks.Children.Add(Btn(LastReview.ScanAll, () => box.Close(ReviewAnswer.All), idleOnly: false));
        }
        var grown = Reading(review.WithOffers(Waiting), SpaceReview.Growing);
        var note = new SelectableTextBlock { Text = review.Note, Foreground = Gray, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10), IsVisible = review.Note.Length > 0 };
        var filter = new TextBox { PlaceholderText = SpaceReview.Filter, Margin = new Thickness(0, 0, 0, 10) };
        Avalonia.Automation.AutomationProperties.SetName(filter, SpaceReview.Filter);
        var detail = Reading(review.Full(), SpaceReview.More);
        filter.TextChanged += (_, _) => detail.Text = review.Full(filter.Text);
        var details = Grid("Auto,*", filter, detail);
        details.IsVisible = false;
        var middle = new Panel();
        middle.Children.Add(grown);
        middle.Children.Add(details);
        Button more = null!;
        more = Btn(SpaceReview.More, () =>
        {
            details.IsVisible = !details.IsVisible;
            grown.IsVisible = !details.IsVisible;
            more.Content = details.IsVisible ? SpaceReview.Less : SpaceReview.More;
        }, idleOnly: false);
        more.IsVisible = review.Rows.Any(r => r.Comparable);
        // The question before anything is written comes after the fresh scan.
        var again = Btn(SpaceReview.Again, () => box.Close(ReviewAnswer.Recompress), idleOnly: false, primary: true);
        again.IsVisible = review.CanRecompress;
        var close = Btn(L.T("Kapat"), () => box.Close(ReviewAnswer.None), idleOnly: false);
        close.IsCancel = true;
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(again);
        right.Children.Add(close);
        var buttons = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(more);
        buttons.Children.Add(right);
        var layout = Grid("Auto,Auto,Auto,*,Auto,Auto", headline, age, looks, middle, note, buttons);
        layout.Margin = new Thickness(12);
        box.Content = layout;
        return box;
    }

    enum ReviewAnswer { None, Recompress, All, Changed }

    async Task ShowReview(SpaceReview review, LastReview? last)
    {
        ReviewAnswer? answer = await ReviewDialog(review, last).ShowDialog<ReviewAnswer?>(this);
        if (answer == ReviewAnswer.Recompress) await RecompressSome(review);
        else if (answer == ReviewAnswer.All) await ReviewLoose(inspect: true, null);
        else if (answer == ReviewAnswer.Changed) await ReviewLoose(inspect: true, last!.Changed);
    }

    /// <summary>Recompresses only the folders picked from the answer.</summary>
    async Task RecompressSome(SpaceReview review)
    {
        var offers = Waiting.ToDictionary(o => o.Path, StringComparer.FromComparison(Native.PathComparison));
        var choices = review.Rows.Where(r => r.Current.LooseFiles > 0)
            .Select(r => (Item: r.Current.Path, Path: SpaceReview.Name(r.Current.Path), Offer: offers.GetValueOrDefault(r.Current.Path), r.Current))
            .OrderByDescending(c => c.Offer != null).ThenByDescending(c => c.Offer?.Gain ?? c.Offer?.Loss).ThenByDescending(c => c.Current.Loose)
            .Select(c => (c.Item, c.Path, c.Offer?.Reason ?? L.F("Yeniden sıkıştırma adayı  {0:N0} dosya · {1}", c.Current.LooseFiles, Fmt.Bytes(c.Current.Loose)),
                c.Offer != null)).ToList();
        if (choices.Count == 1) { await ReviewLoose(inspect: false, [choices[0].Item]); return; }
        List<string>? picked = await ChooseDialog(SpaceReview.Again, choices, ClientSize.Width, all: true).ShowDialog<List<string>?>(this);
        if (picked is { Count: > 0 }) await ReviewLoose(inspect: false, picked);
    }

    /// <summary>The last answer at once when there is one; only the first time everything has to be read.</summary>
    async Task OpenReview()
    {
        if (busy) return;
        LastReview? last = memory.CanProcess ? new LastReview(memory, Recompress.Candidates(memory)) : null;
        if (last is { Ready: true }) await ShowReview(last.Review(), last);
        else await ReviewLoose(inspect: true, null);
    }

    // Reviewing is always read-only. Recompression is a separate action, with a
    // fresh, protected scan both before the question and after confirmation.
    /// <summary>With <paramref name="only"/> just those folders are read and the kept figures of the others stand.</summary>
    async Task ReviewLoose(bool inspect, IReadOnlyList<string>? only)
    {
        if (busy) return;
        LastReview? standingReview = null;
        List<RepeatApproval>? loose = null;
        SpaceReview? review = null;
        using (var lease = BeginChecked())
        {
            if (lease == null) return;
            List<string> candidates = Recompress.Candidates(memory);
            if (!memory.CanProcess) { ShowProtectionState(); return; }
            if (candidates.Count == 0)
            {
                await Tell(L.T("Listede RomRedux'ün sıkıştırdığı bir hedef yok."));
                return;
            }
            // The comparison belongs to the history and stays there; a recompression goes on in the first tab.
            string? failure = null;
            string standing = historySummary.Text ?? "";
            if (!inspect) tabs.SelectedIndex = 0;
            SetBusy(true);
            Engine eng = engine = memory.CreateEngine();
            cts = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            progressText.Text = L.T("Taranıyor");
            if (inspect)
            {
                reviewing = true;
                historySummary.Text = progressText.Text;
                stopReview.IsVisible = true;
                spaceReview.IsVisible = false;
            }
            try
            {
                if (inspect)
                {
                    DateTime started = DateTime.UtcNow;
                    List<string> wanted = only == null ? candidates : [.. candidates.Intersect(only, StringComparer.FromComparison(Native.PathComparison))];
                    review = await Task.Run(() => SpaceReview.Measure(memory, eng, wanted, token));
                    token.ThrowIfCancellationRequested();
                    preview.StartMeasurement(candidates);
                    recentCheck = "";
                    foreach (var row in review.Rows) ShowRow(row.Current, "measure", false);
                    if (SavedReview.Keep(memory, review, started, only == null ? null : wanted) is { } kept)
                    {
                        standingReview = new LastReview(memory, candidates, kept);
                        if (only != null) review = standingReview.Review();
                    }
                    result.Text = review.Brief;
                }
                else
                {
                    Algorithm chosen = Method;
                    loose = await Task.Run(() => Recompress.Prepare(memory, eng, token, chosen, only));
                    token.ThrowIfCancellationRequested();
                    if (loose.Count == 0)
                        await Tell(L.F("{0} hedef kontrol edildi. Yeniden sıkıştırma adayı bulunamadı.", only?.Count ?? candidates.Count) + "\n\n" + Recompress.Hint);
                }
            }
            catch (OperationCanceledException)
            {
                review = null;
                loose = null;
                result.Text = L.T("Durduruldu; hiçbir dosyaya dokunulmadı.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                review = null;
                loose = null;
                result.Text = failure = e.Message;
            }
            finally
            {
                SetBusy(false);
                engine = null;
                cts.Dispose();
                cts = null;
                progressText.Text = L.T("Hazır");
                if (inspect)
                {
                    reviewing = false;
                    historySummary.Text = standing;
                    stopReview.IsVisible = false;
                    spaceReview.IsVisible = true;
                }
                disks.Reload();
            }
            if (inspect && failure != null && !closeWhenDone) await Tell(failure);
        }
        if (closeWhenDone) { Close(); return; }
        if (review != null)
        {
            await ShowReview(review, standingReview);
            return;
        }
        if (loose == null || loose.Count == 0) return;
        if (!await Ask(L.F("{0} hedefte {1:N0} uygun dosya var. Toplam boyut {2}. Kazanç daha düşük olabilir.\n\n{3}\n\nYeniden sıkıştırılsın mı?",
                loose.Count, loose.Sum(r => (long)r.Files), Fmt.Bytes(Savings.Clamp(loose.Sum(r => (decimal)r.Bytes))),
                string.Join("\n", loose.OrderByDescending(r => r.Bytes).Take(8).Select(r => r.Path)))))
            return;
        await RunChecked("compress", loose.Select(r => r.Path).ToList(), null, loose);
    }

    bool settingRepeat;

    async Task SetRepeat(ComboBox box)
    {
        if (settingRepeat || box.SelectedIndex < 0) return;
        var wanted = (Schedule.Repeat)box.SelectedIndex;
        string? why = null;
        if (wanted == Schedule.Repeat.Off || SaveProfile())
        {
            why = Schedule.Set(wanted, elevated);
            if (why == null) return;
        }
        settingRepeat = true;
        box.SelectedIndex = (int)Schedule.Current();
        settingRepeat = false;
        if (why != null) await Tell(L.T("Otomatik tekrar ayarlanamadı:\n\n") + why);
    }

    void ShowRow(TargetResult r, string action, bool cancelled)
    {
        if (Row(r.Path) is not { } row) return;
        preview.Remember(r, action, cancelled);
        long saved = r.Logical - r.DiskAfter;
        row[1] = r.Unavailable ? "–" : Fmt.Bytes(r.Logical);
        row[2] = !r.Unavailable && (Native.PerFileSizes || action != "measure") ? Approx + Fmt.Bytes(r.DiskAfter) : "–";
        row[3] = saved > 0 && (Native.PerFileSizes || action != "measure") ? $"{Approx}{Fmt.Bytes(saved)} ({Fmt.Percent(saved, r.Logical)})" : "–";
        string done = action == "compress" ? L.T("sıkıştırıldı") : L.T("geri açıldı");
        // Btrfs says whether a file is compressed, not how small it became: the measure counts the files.
        bool packed = Native.PerFileSizes ? saved > 0 : r.AlreadyCompressed > 0;
        string measured = !packed ? L.T("sıkıştırılmamış")
            : Native.PerFileSizes ? L.T("sıkıştırılmış")
            : L.F("{0:N0} / {1:N0} dosya sıkıştırılmış", r.AlreadyCompressed, r.Files);
        SetStatus(row,
            r.Files == 0 ? L.T("dosya yok ya da erişilemedi")
            : action == "measure" && packed && r.LooseFiles > 0 ? L.F("{0:N0} aday dosya · {1}", r.LooseFiles, Fmt.Bytes(r.Loose))
            : action == "measure" ? measured
            : cancelled ? L.T("durduruldu, yarım kaldı")
            : r.Failed > 0 ? L.F("{0}, {1:N0} başarısız", done, r.Failed)
            : done);
    }

    string Summary(string action, List<TargetResult> results, Engine eng, TimeSpan elapsed, RunReport report, string? estimate)
    {
        bool compress = action == "compress";
        long before = results.Sum(r => r.DiskBefore), after = results.Sum(r => r.DiskAfter);
        int changed = results.Sum(r => r.Changed), skipped = results.Sum(r => r.Skipped), failed = results.Sum(r => r.Failed);

        var text = new StringBuilder();
        text.AppendLine(L.F("{0} {1} · {2} hedef · süre {3}", (compress ? L.T("Sıkıştırma") : L.T("Geri açma")), (eng.Cancelled ? L.T("durduruldu") : L.T("bitti")), results.Count, Fmt.Duration(elapsed)));
        text.AppendLine(compress
            ? L.F("Diskte: {0}{1} → {2} · kazanç {3} ({4})", Approx, Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(before - after), Fmt.Percent(before - after, before))
            : L.F("Diskte: {0}{1} → {2} · {3} geri doldu", Approx, Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(after - before)));
        if (estimate != null) text.AppendLine(estimate);
        text.AppendLine(L.F("Dosyalar: {0:N0} {1} · {2:N0} atlandı · {3:N0} başarısız", changed, (compress ? L.T("sıkıştırıldı") : L.T("geri açıldı")), skipped, failed));
        if (compress && SelectionPreview.HollowNote(results) is { } hollow) text.AppendLine(hollow);
        foreach (var (drive, free, now) in report.Free)
            text.AppendLine(L.F("Boş alan ({0}): {1} → {2}", DriveName(drive), Fmt.Bytes(free), Fmt.Bytes(now)));
        if (Platform.FreeNote is { } note) text.AppendLine(note);
        if (compress && skipped > 0)
            text.AppendLine(L.T("Atlananlar: küçük, zaten sıkıştırılmış ya da sıkışmayan türde (video, resim, arşiv) dosyalar."));
        if (failed > 0)
        {
            if (eng.AccessDenied > 0 && !elevated)
                text.AppendLine(L.F("{0:N0} dosyaya erişim reddedildi: {1}.", eng.AccessDenied, (Platform.CanRestartAsAdmin ? L.T("yönetici olarak yeniden başlatıp tekrar dene") : L.T("yönetici olarak açıp tekrar dene"))));
            text.AppendLine(L.T("Başarısız dosyalardan örnekler:"));
            foreach (string error in eng.Errors.Take(8)) text.AppendLine("  " + error);
            text.AppendLine(L.T("Hepsi sebebiyle birlikte Hafıza sekmesinde, bu işlemin raporunda."));
        }
        return text.ToString().TrimEnd();
    }

    static string DriveName(string drive) => drive.Length > 1 ? drive.TrimEnd('\\', '/') : drive;

    // ---------------------------------------------------------------- suggestions

    async Task RunScanAsync()
    {
        if (busy) return;
        using var lease = BeginChecked();
        if (lease == null) return;
        scanning = true;
        SetBusy(true);
        Engine eng = engine = memory.CreateEngine();
        cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        List<Suggestion>? found = null;
        string problem = L.T("Tarama durduruldu; önceki öneriler duruyor.");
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
            problem = L.T("Tarama yarıda kaldı: ") + (e.InnerException ?? e).Message;
        }

        if (found != null)
        {
            memory.Suggestions = found;
            memory.ScanDate = DateTime.Now;
            SaveProfile();
            FillSuggestions();
        }
        scanning = false;
        SetBusy(false);
        scanStatus.Text = found == null ? problem : L.F("Tarama bitti · {0:N0} dosyaya bakıldı.", eng.ScannedFiles);
        progressText.Text = found == null ? L.T("Durdu") : L.T("Hazır");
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
        if (s.NeedsEstimate) return (SelectionPreview.Rescan, Gray, 2);
        if (s.EstimatedGain <= 0) return (L.T("Bu yöntemle kazanç beklenmiyor."), Gray, 2);
        long changed = s.Logical > 0 ? 100 * s.RecentBytes / s.Logical : 0;
        string text = changed < 20 ? L.T("Uygun")
            : changed < 50 ? L.F("Kısmen: 14 günde %{0}'i değişti, o kısım geri açılır", changed)
            : L.F("Önerilmez: 14 günde %{0}'i değişti, kazanç kalmaz", changed);
        IBrush? color = changed < 20 ? null : changed < 50 ? Gray : FailedColor;
        if (changed < 50 && !elevated && Platform.IsAdminFolder(s.Path)) text += L.T(", yönetici olarak açınca");
        if (changed < 20 && Native.PerFileSizes && s.OnDisk < s.Logical - s.Logical / 50) text += L.T(", bir kısmı zaten sıkıştırılmış");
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
        foreach (var suggestion in memory.Suggestions) suggestion.SelectMethod(preview.Method);
        var marked = new HashSet<string>(Picked().Select(s => s.Path), Platform.Paths);
        // A folder that is in the compress list is no longer a suggestion; it comes back when it leaves that list.
        var guard = memory.CreateEngine();
        var rows = memory.Suggestions.Where(s => !guard.IsProtected(s.Path) && Directory.Exists(s.Path) && Row(s.Path) == null)
            .Select(s => (Folder: s, Verdict: Verdict(s))).ToList();
        rows.Sort((a, b) =>
        {
            int order = suggestSort switch
            {
                0 => string.Compare(a.Folder.Path, b.Folder.Path, true, Fmt.Culture),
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
                s.NeedsEstimate ? "–" : $"≈ {Fmt.Bytes(s.EstimatedGain)} ({Fmt.Percent(s.EstimatedGain, s.Logical)})",
                verdict.Text,
            ], marked.Contains(s.Path), verdict.Color);
        }
        for (int i = 0; i < SuggestTitles.Length; i++)
            suggestions.SetHead(i, SuggestTitles[i] + (i != suggestSort ? "" : suggestDescending ? " ▼" : " ▲"));
        ShowPicked();
        string when = (memory.ScanDate is { } scanned ? Fmt.When(scanned) : "");
        scanSummary.Text =
            memory.ScanDate == null ? L.T("Henüz tarama yapılmadı.")
            : rows.Any(r => r.Folder.NeedsEstimate) ? SelectionPreview.Rescan
            : suggestions.Rows.Count == 0 ? L.F("Son tarama: {0} · sıkıştırmaya değer klasör bulunamadı", when)
            : L.F("Son tarama: {0} · {1} aday · önerilmeyenler dışında tahmini kazanç ≈ {2}", when, suggestions.Rows.Count, Fmt.Bytes(total));
    }

    /// <summary>Says under the list what the ticked rows add up to.</summary>
    void ShowPicked()
    {
        List<Suggestion> picked = Picked();
        pickSummary.Text = picked.Count == 0 ? L.T("İşaretli klasör yok.")
            : picked.Any(s => s.NeedsEstimate) ? SelectionPreview.Rescan
            : L.F("İşaretli: {0} klasör · {1} · tahmini kazanç ≈ {2}", picked.Count, Fmt.Bytes(picked.Sum(s => s.Logical)), Fmt.Bytes(picked.Sum(s => s.EstimatedGain)));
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
        if (found == 0) await Tell(L.T("İşaretlenecek uygun öneri yok."));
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
            await Tell(L.T("Önce önerilerden en az birini işaretle."));
            return;
        }
        // The scan has measured these folders already: its numbers go into the new rows, nothing is measured twice.
        await AddTargets(picked.Select(s => s.Path), measure: false);
        foreach (Suggestion s in picked)
        {
            if (Row(s.Path) is not { } row || row[4] != Unmeasured) continue;
            preview.Remember(s);
            long saved = s.Logical - s.OnDisk;
            row[1] = Fmt.Bytes(s.Logical);
            row[2] = Native.PerFileSizes ? Fmt.Bytes(s.OnDisk) : "–";
            row[3] = saved > 0 && Native.PerFileSizes ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, s.Logical)})" : "–";
            SetStatus(row, SelectionPreview.ScanStatus(s.NeedsEstimate ? null : s.EstimatedGain));
        }
        UncheckSuggestions();
        FillSuggestions();
        RefreshSelection();
        tabs.SelectedIndex = 0;
    }

    /// <summary>Moves the ticked suggestions to Korunanlar: no run enters them and no scan offers them again.</summary>
    async Task ProtectSuggested()
    {
        List<string> paths = Picked().Select(s => s.Path).ToList();
        if (paths.Count == 0)
        {
            await Tell(L.T("Önce önerilerden en az birini işaretle."));
            return;
        }
        foreach (string path in paths)
        {
            if (!memory.Excluded.Contains(path, Platform.Paths)) memory.Excluded.Add(path);
            // A protected folder has no place in the compress list either.
            if (Row(path) is { } row) targets.Remove(row);
        }
        memory.Suggestions.RemoveAll(s => paths.Contains(s.Path, Platform.Paths));
        InvalidateReadings(memory.Targets);
        bool saved = SaveTargets();
        FillProtected();
        FillSuggestions();
        scanStatus.Text = saved ? L.F("{0} klasör Korunanlar'a alındı.", paths.Count) : memory.Warning;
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
        idle.Reset();
        UpdateIdleStrip();
        var open = history.Items.OfType<TreeViewItem>().Where(n => n.IsExpanded).SelectMany(n => (List<HistoryEntry>)n.Tag!).ToHashSet();
        List<List<HistoryEntry>> runs = memory.Runs();
        history.Items.Clear();
        foreach (List<HistoryEntry> run in Enumerable.Reverse(runs))
        {
            TreeViewItem node = Node(RunTitle(run), run, lazy: true);
            history.Items.Add(node);
            if (run.Any(open.Contains)) node.IsExpanded = true;
        }

        UpdateChart();
        HistoryEntry? last = memory.History.LastOrDefault(h => h.Action == "compress");
        historySummary.Text = runs.Count == 0
            ? L.T("Bu bilgisayarda henüz işlem yapılmadı.")
            : L.F("{0} işlem · ", runs.Count) +
              (last == null ? L.T("henüz sıkıştırma yok") : L.F("son sıkıştırma: {0}", Date(last.When)));
        foreach (TableRow row in targets.Rows) row[5] = LastCompressed((string)row.Tag);
    }

    static string RunTitle(List<HistoryEntry> run)
    {
        bool compress = run[0].Action == "compress";
        long before = run.Sum(h => h.Before), after = run.Sum(h => h.After);
        int failed = run.Sum(h => h.Failed);
        var text = new StringBuilder(Date(run[^1].When));
        text.Append(compress ? L.F(" · Sıkıştırma · {0}", run[0].Algorithm) : L.T(" · Geri açma"));
        if (run.Any(h => h.Cancelled)) text.Append(L.T(" (yarım)"));
        text.Append(L.F(" · {0:N0} hedef · ", run.Count));
        text.Append(compress ? L.F("kazanç {0}{1}", Approx, Fmt.Bytes(before - after)) : L.F("{0}{1} geri doldu", Approx, Fmt.Bytes(after - before)));
        text.Append(L.F(" · süre {0}", Fmt.Duration(TimeSpan.FromSeconds(run.Sum(h => h.Seconds)))));
        if (failed > 0) text.Append(L.F(" · {0:N0} başarısız", failed));
        return text.ToString();
    }

    static string EntryLine(HistoryEntry h)
    {
        bool compress = h.Action == "compress";
        var text = new StringBuilder($"{h.Path} · {Approx}{Fmt.Bytes(h.Before)} → {Fmt.Bytes(h.After)} · ");
        text.Append(compress ? L.F("kazanç {0}", Fmt.Bytes(h.Before - h.After)) : L.F("{0} geri doldu", Fmt.Bytes(h.After - h.Before)));
        if (compress && !h.Cancelled && h.Estimated is long estimate) text.Append(L.F(" · tahmin ≈ {0}", Fmt.Bytes(estimate)));
        text.Append(L.F(" · {0:N0} {1} · {2:N0} atlandı", h.Changed, (compress ? L.T("sıkıştırıldı") : L.T("geri açıldı")), h.Skipped));
        if (h.Failed > 0) text.Append(L.F(" · {0:N0} başarısız", h.Failed));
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
                    (oneReason ? "" : " · " + L.Reason(f.Reason))));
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
            ? L.F("Diskte: {0}{1} → {2} · kazanç {3} ({4})", Approx, Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(before - after), Fmt.Percent(before - after, before))
            : L.F("Diskte: {0}{1} → {2} · {3} geri doldu", Approx, Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(after - before))));
        if (SelectionPreview.EstimateNote(run) is { } estimate) node.Items.Add(Node(estimate));
        node.Items.Add(Node(L.F("Dosyalar: {0:N0} {1} · {2:N0} atlandı · {3:N0} başarısız", changed, (compress ? L.T("sıkıştırıldı") : L.T("geri açıldı")), skipped, failed)));
        if (report != null)
        {
            foreach (var (drive, free, now) in report.Free)
                node.Items.Add(Node(L.F("Boş alan ({0}): {1} → {2}", DriveName(drive), Fmt.Bytes(free), Fmt.Bytes(now))));
            node.Items.Add(Node(report.Elevated ? L.T("Yönetici olarak çalıştı.") : L.T("Yönetici olmadan çalıştı.")));
        }
        if (failed > 0) node.Items.Add(FailureNode(run, report, failed));
        TreeViewItem list = Node(L.F("Hedefler: {0:N0}", run.Count));
        foreach (HistoryEntry h in run) list.Items.Add(Node(EntryLine(h), h, h.Failed > 0 ? FailedColor : null));
        node.Items.Add(list);
    }

    TreeViewItem FailureNode(List<HistoryEntry> run, RunReport? report, int failed)
    {
        TreeViewItem node = Node(L.F("Başarısız dosyalar: {0:N0}", failed), color: FailedColor);
        if (report == null)
        {
            // Without a report the history lines still say which target lost how many files; only the names are gone.
            node.Items.Add(Node(run[0].Run.Length == 0
                ? L.T("Bu kayıt raporlardan önce yazıldı: dosyaların adı ve sebebi tutulmadı, yalnızca hangi hedefte kaç tane olduğu.")
                : L.T("Bu işlemin rapor dosyası bulunamadı: dosyaların adı ve sebebi yok, yalnızca hangi hedefte kaç tane olduğu.")));
            foreach (HistoryEntry h in run.Where(h => h.Failed > 0).OrderByDescending(h => h.Failed))
                node.Items.Add(Node(L.F("{0} · {1:N0} dosya", h.Path, h.Failed), h));
            return node;
        }
        // A target whose line was deleted from the run is no longer part of its report.
        var groups = report.Failed.Where(g => run.Any(h => Platform.Paths.Equals(h.Path, g.Target))).ToList();
        if (!report.Elevated && groups.Any(g => g.Files.Any(f => f.Reason == Engine.DeniedReason)))
            node.Items.Add(Node(L.T("Erişimi reddedilenler için: yönetici olarak yeniden başlat ve aynı klasörleri yeniden sıkıştır.")));
        foreach (var group in groups)
        {
            string reasons = string.Join(", ", group.Files.GroupBy(f => f.Reason).OrderByDescending(r => r.Count()).Select(r => $"{r.Count():N0} {L.Reason(r.Key)}"));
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
            await Tell(L.T("Bu yol artık yok."));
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
        if (picked.Count > 1 && !await Ask(L.F("Bu işlemin {0:N0} hedefinin kaydı ve raporu silinsin mi? Dosyalara dokunulmaz.", picked.Count))) return;
        int left = memory.Forget(picked);
        SavedReview.Prune(memory);
        ShowProtectionState();
        if (left > 0) await Tell(L.F("{0:N0} rapor dosyası silinemedi; kayıtlar silindi.", left));
        FillHistory();
    }

    async Task ClearHistory()
    {
        if (busy)
        {
            await Tell(L.T("Önce süren işlemin bitmesini bekle."));
            return;
        }
        if (memory.History.Count == 0)
        {
            await Tell(L.T("Geçmiş zaten boş."));
            return;
        }
        if (!await Ask(L.T("Bütün geçmiş ve raporlar silinsin mi? Liste, Korunanlar ve dosyalar olduğu gibi kalır; sıkışık dosyalar sıkışık kalır."))) return;
        int left = memory.ClearHistory();
        SavedReview.Prune(memory);
        ShowProtectionState();
        if (left > 0) await Tell(L.F("{0:N0} rapor dosyası silinemedi; kayıtlar silindi.", left));
        FillHistory();
    }

    void FillProtected()
    {
        excluded.Clear();
        foreach (string path in Engine.BuiltInProtected) excluded.Add(path, [path + L.T("   (sabit)"), FolderSizes.Text(path)]);
        foreach (string path in memory.Excluded) excluded.Add(path, [path, FolderSizes.Text(path)]);
        ReadProtectedSizes();
    }

    /// <summary>Fills in the sizes while the Protected page is in view; the user's own folders come first.</summary>
    void ReadProtectedSizes()
    {
        if (tabs.SelectedIndex == 3) ReadSizes(FolderSizes.Pending(Shielded));
    }

    void ReadSizes(string[] wanted)
    {
        if (sizing.IsCancellationRequested) return;
        // A folder added while a large one is being read does not wait for it.
        string[] paths = wanted.Where(sizesAsked.Add).ToArray();
        if (paths.Length == 0) return;
        FolderSizes.Read(paths, path => Dispatcher.UIThread.Post(() => Latest.ShowSizeText(path)),
            path => Dispatcher.UIThread.Post(() => Latest.ShowProtectedSize(path)), sizing.Token);
    }

    void ShowSizeText(string path)
    {
        foreach (TableRow row in excluded.Rows)
            if ((string)row.Tag == path) row[1] = FolderSizes.Text(path);
    }

    void ShowProtectedSize(string path)
    {
        sizesAsked.Remove(path);
        ShowSizeText(path);
        ShowDiskShare(CheckedPaths());
    }

    async Task AddProtected()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Hiç dokunulmayacak klasörü seç") });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } chosen) return;
        string path = Engine.Normalize(chosen);
        if (memory.Excluded.Contains(path, Platform.Paths)) return;
        memory.Excluded.Add(path);
        InvalidateReadings(memory.Targets);
        SaveProfile();
        FillProtected();
        FillSuggestions();
    }

    void RemoveProtected()
    {
        int index = excluded.List.SelectedIndex - Engine.BuiltInProtected.Length;
        if (index < 0 || index >= memory.Excluded.Count) return;
        string path = memory.Excluded[index];
        InvalidateReadings(memory.Targets);
        memory.Excluded.RemoveAt(index);
        if (!SaveProfile() && !memory.NeedsReview) memory.Excluded.Insert(index, path);
        FillProtected();
        FillSuggestions();
    }
}
