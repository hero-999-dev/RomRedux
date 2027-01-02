using System.Diagnostics;
using System.Security.Principal;
using System.Text;

namespace RomRedux;

public sealed partial class MainForm : Form
{
    const string Title = "RomRedux";

    static (Algorithm Value, string Label)[] Algorithms =>
    [
        (Algorithm.Lzx, L.T("LZX — en çok yer açar, en yavaş")),
        (Algorithm.Xpress16K, L.T("XPRESS16K — dengeli")),
        (Algorithm.Xpress8K, L.T("XPRESS8K — hızlı")),
        (Algorithm.Xpress4K, L.T("XPRESS4K — en hızlı, en az kazanç")),
    ];

    readonly string? memoryFile;
    readonly string builtIn;
    readonly Memory memory;
    readonly bool elevated;
    readonly DiskPanel disks = new() { Dock = DockStyle.Top };
    // Without a name of its own, a screen reader takes the text before a control for it: the tabs here, the lists below.
    readonly ThemedTabs tabs = new ThemedTabs { Dock = DockStyle.Fill, AccessibleName = "RomRedux" };
    readonly ListView targets = new QuietList { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, AllowDrop = true, ShowItemToolTips = true };
    readonly TreeView history = new() { Dock = DockStyle.Fill, HideSelection = false };
    readonly ListView suggestions = new QuietList { Coloured = 4, Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, ShowItemToolTips = true };
    readonly ListView excluded = new QuietList { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true };
    // A reading under way goes on for the window that takes over.
    readonly CancellationTokenSource sizing;
    readonly HashSet<string> sizesAsked;
    volatile MainForm? heir;
    readonly MethodList algorithm;
    Control methodPanel = null!;
    readonly ThemedCombo language = new() { Width = 110, Margin = Padding.Empty };
    readonly ThemedCombo theme = new() { Margin = Padding.Empty };
    readonly ProgressBar progress = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right, Height = 10, Maximum = 1000 };
    readonly Label progressText = Line();
    readonly Label currentFile = Line();
    readonly Label historySummary = Line();
    readonly Words watchLine = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Margin = new Padding(0, 0, 0, 6) };
    readonly Label scanSummary = Line();
    readonly Label scanStatus = Line();
    readonly Label pickSummary = Line();
    readonly SelectionPreview preview;
    readonly CheckBox autoMeasure = new ThemedCheck();
    readonly Label readingNote = Line();
    Control readingOptions = null!;
    Activity activity = new();
    string recentCheck = "";
    readonly Label selectedCount = new(), totalSize = new(), diskSize = new(), estimatedGain = new();
    readonly Label diskShare = Line();
    Button adminStrip = null!;
    TourView? tour;
    Button scanButton = null!, guideButton = null!;
    Control welcome = null!, toolbar = null!, selectionBar = null!;
    Button measure = null!, compress = null!, decompress = null!, remove = null!, removeMissing = null!;
    readonly TextBox result = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
    readonly System.Windows.Forms.Timer tick = new() { Interval = 200 };
    readonly List<Button> idleButtons = [];
    readonly Button stop, stopScan, stopReview, pause;
    Button spaceReview = null!;
    bool reviewing;

    Engine? engine;
    CancellationTokenSource? cts;
    bool busy, scanning, measuring, closeWhenDone, changingList;
    // A measurement changes no file and works from its own copy, so settings and the method stay open during it.
    bool Locked => busy && (!measuring || idle.Checking);

    // The suggestions' columns; a click on a head sorts by it, largest estimated gain first until then.
    static string[] SuggestTitles => [L.T("Klasör"), L.T("Boyut"), L.T("Sıkışabilir"), L.T("Tahmini kazanç"), L.T("Öneri")];
    int suggestSort = 3;
    bool suggestDescending = true;
    int ticks;

    public MainForm() : this((string?)null) { }

    public MainForm(string? memoryFile) : this(memoryFile, null) { }

    /// <summary>With the memory the program has already read.</summary>
    internal MainForm(Memory memory) : this(null, null, memory) { }

    /// <summary>With <paramref name="from"/>, the same work in a new window: another language has just been chosen there.</summary>
    MainForm(string? memoryFile, MainForm? from, Memory? known = null)
    {
        this.memoryFile = memoryFile;
        memory = from?.memory ?? known ?? Memory.Load(memoryFile);
        if (memoryFile == null && from == null) FolderSizes.KeepBeside(memory);
        (sizing, sizesAsked) = from == null ? (new(), []) : (from.sizing, from.sizesAsked);
        preview = from?.preview ?? new SelectionPreview { Chosen = false };
        L.Use(memory.Language);
        builtIn = L.Code;
        if (from != null) elevated = from.elevated;
        else using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);

        SuspendLayout();
        building = [];
        Text = Title + (elevated ? L.T(" (yönetici)") : "");
        Font = new Font("Segoe UI", 9f);
        BackColor = Theme.Canvas;
        ForeColor = Theme.Ink;
        algorithm = new MethodList(Font);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1120, 700);
        MinimumSize = new Size(920, 580);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = LoadIcon();
        TaskbarIcon.Bind(this);
        Tray.Hear(this);
        FocusRing.Watch();

        stop = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        stopScan = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        stopReview = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        stopReview.Visible = false;
        pause = Btn(L.T("Duraklat"), TogglePause, idleOnly: false);
        stop.Enabled = stopScan.Enabled = stopReview.Enabled = pause.Enabled = false;
        scanStatus.ForeColor = currentFile.ForeColor = Theme.Muted;

        var diskRow = new RowStyle(SizeType.Absolute);
        var root = Grid(diskRow, Auto, Auto, Auto, Fill);
        root.Padding = new Padding(10);
        root.Controls.Add(BuildDiskStrip(diskRow), 0, 0);
        root.Controls.Add(BuildProtectionStrip(), 0, 1);
        root.Controls.Add(BuildUpdateStrip(), 0, 2);
        root.Controls.Add(BuildIdleStrip(), 0, 3);
        targets.AccessibleName = L.T("Klasör / dosya");
        suggestions.AccessibleName = L.T("Öneriler");
        history.AccessibleName = L.T("Hafıza");
        excluded.AccessibleName = L.T("Korunanlar");
        tabs.TabPages.Add(Page(L.T("Sıkıştır"), BuildCompressPage()));
        tabs.TabPages.Add(Page(L.T("Öneriler"), BuildSuggestPage()));
        tabs.TabPages.Add(Page(L.T("Hafıza"), BuildHistoryPage()));
        tabs.TabPages.Add(Page(L.T("Korunanlar"), BuildProtectedPage()));
        tabs.TabPages.Add(Page(L.T("Ayarlar"), BuildSettingsPage(from)));
        root.Controls.Add(tabs, 0, 4);
        Controls.Add(root);

        changingList = true;
        foreach (string path in memory.Targets) targets.Items.Add(NewRow(path));
        changingList = false;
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
        if (memoryFile == null && from == null) Shown += (_, _) =>
        {
            if (!Updater.WindowReady()) { HandOver(); return; }
            if (Uninstall.Asked) { BeginInvoke(() => _ = RemoveSelf()); return; }
            Uninstall.Stay(memory.ProfileFile);
            if (memory.MovedIn)
            {
                memory.MovedIn = false;
                SaveProfile();
                result.Text = Moving.Done;
            }
            // Before anything else starts: the answer may be that this copy ends here.
            if (Moving.Asked || Updater.JustUpdated && !Background.Reviewing && Asked == null && memory is { MoveAsked: false, CanProcess: true } && Moving.Possible(MovePlan))
                BeginInvoke(async () =>
                {
                    await MoveIn(first: true);
                    if (!IsDisposed) Begin();
                });
            else Begin();
        };
        if (memoryFile == null) Activated += (_, _) => _ = CheckMissing();
        tick.Tick += OnTick;
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Ram.Release(asleep: true); };
        waiting.Tick += (_, _) => TakeFolder();
        FormClosed += (_, _) => { waiting.Dispose(); idleReady = false; idle.Reset(); tick.Dispose(); };
        Disposed += (_, _) => { if (heir == null) sizing.Cancel(); }; // also without a close: the reading must not outlive its window
        foreach (Control part in building) part.ResumeLayout(false);
        building = null;
        ResumeLayout(true);
        if (from == null) return;
        StartPosition = FormStartPosition.Manual;
        Bounds = from.WindowState == FormWindowState.Normal ? from.Bounds : from.RestoreBounds;
        if (from.WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
    }

    /// <summary>What the first window does once it is there.</summary>
    void Begin()
    {
        idleReady = true;
        if (Updater.CheckOnStartup) _ = CheckUpdate(manual: false);
        // An update ends the copy beside the clock. Without it nothing watches the folders either.
        if (background.Checked && (Updater.JustUpdated || memory.WatchFolders) && !Background.Running(memory.ProfileFile)) Background.StartCopy(elevated);
        ShellMenu.Refresh();
        if (Asked is { } folder)
        {
            Asked = null;
            OpenFolder(folder);
            return;
        }
        if (Background.Reviewing)
        {
            BeginInvoke(ShowFound);
            return;
        }
        _ = MeasureAtStartup();
        BeginInvoke(ShowFirstGuide);
    }

    /// <summary>What the memory file does not hold: marks, figures, notes and the open tab of the window being replaced.</summary>
    void TakeOver(MainForm from)
    {
        // Texts written in the previous language stay behind; the memory has just given their translations.
        bool same = from.builtIn == builtIn;
        changingList = true;
        foreach (ListViewItem old in from.targets.Items)
        {
            if (Row((string)old.Tag!) is not { } row) continue;
            row.Checked = old.Checked;
            for (int i = 1; i <= 3; i++)
                if (same || row.SubItems[i].Text == "–") row.SubItems[i].Text = old.SubItems[i].Text;
            if (same) SetStatus(row, old.SubItems[4].Text);
        }
        changingList = false;
        if (!same)
            foreach (var (path, status) in preview.ScanRows())
                if (Row(path) is { } row) SetStatus(row, status);
        var marked = from.suggestions.CheckedItems.Cast<ListViewItem>().Select(i => ((Suggestion)i.Tag!).Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (ListViewItem item in suggestions.Items) item.Checked = marked.Contains(((Suggestion)item.Tag!).Path);
        chartPeriod.SelectedIndex = from.chartPeriod.SelectedIndex;
        chartMode.SelectedIndex = from.chartMode.SelectedIndex;
        if (same) (recentCheck, result.Text, checkNote.Text) = (from.recentCheck, from.result.Text, from.checkNote.Text);
        if (from.offered is { } release)
        {
            ShowOffer(release);
            updateStrip.Visible = from.offerOpen;
            offerOpen = from.offerOpen;
        }
        tabs.SelectedIndex = from.tabs.SelectedIndex;
        idleReady = from.idleReady;
    }

    /// <summary>The same window in the language just chosen. Nothing is read or started again.</summary>
    void Rebuild(Func<MainForm, Control> focus)
    {
        if (IsDisposed || busy) return;
        var next = new MainForm(memoryFile, this);
        if (Program.Windows.MainForm == this) Program.Windows.MainForm = next;
        next.Show();
        heir = next;
        focus(next).Focus();
        HandOver();
        if (memoryFile == null) ShellMenu.Refresh();
        foreach (string folder in foldersAsked) next.OpenFolder(folder);
        // What was on its way to this window just now.
        foreach (string path in sizesAsked.ToArray())
            if (FolderSizes.Pending([path]).Length == 0) next.ShowProtectedSize(path);
    }

    // ---------------------------------------------------------------- layout

    static RowStyle Auto => new(SizeType.AutoSize);
    static RowStyle Fill => new(SizeType.Percent, 100);

    // Every part added to a page made it lay out all the others again. While a window is built they wait for the end.
    static List<Control>? building;

    static T Building<T>(T container) where T : Control
    {
        if (building == null) return container;
        container.SuspendLayout();
        building.Add(container);
        return container;
    }

    static TableLayoutPanel Grid(params RowStyle[] rows)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (RowStyle row in rows) grid.RowStyles.Add(row);
        return Building(grid);
    }

    static TabPage Page(string title, Control content)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = false, BackColor = Theme.Surface, Padding = new Padding(9) };
        page.Controls.Add(content);
        return page;
    }

    static Label Line() => new()
    {
        AutoSize = false,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Height = 22,
        AutoEllipsis = true,
        UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    static FlowLayoutPanel Bar() => Building(new FlowLayoutPanel
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 0, 2),
    });

    Button Btn(string text, Action click, bool idleOnly = true, bool primary = false)
    {
        var button = new ThemedButton
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6, 0, 6, 0),
            Margin = new Padding(0, 0, 6, 4),
            UseVisualStyleBackColor = true,
            Primary = primary,
        };
        if (primary)
        {
            button.Font = new Font(Font, FontStyle.Bold);
            button.ApplyAccent();
        }
        button.Click += (_, _) => click();
        if (idleOnly) idleButtons.Add(button);
        return button;
    }

    // Keep room for the files even with several removable disks attached.
    Control BuildDiskStrip(RowStyle diskRow)
    {
        var strip = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(3, 0, 3, 6) };
        strip.Controls.Add(disks);
        void Fit()
        {
            int rows = Math.Clamp((ClientSize.Height * 96 / DeviceDpi - 480) / 70, 1, 4);
            diskRow.Height = Math.Min(disks.Height, rows * disks.RowHeight) + strip.Margin.Vertical;
        }
        int height = 0;
        disks.SizeChanged += (_, _) =>
        {
            if (height == disks.Height) return;
            height = disks.Height;
            Fit();
        };
        ClientSizeChanged += (_, _) => Fit();
        Fit();
        return strip;
    }

    /// <summary>A framed button like the update check. It says itself what a click does and what for.</summary>
    Button BuildAdminStrip()
    {
        Button box = Btn(L.T("Yönetici olarak aç: korumalı klasörler için"), RestartAsAdmin);
        string note = L.T("Yönetici değil: Program Files gibi korumalı klasörlerde bazı dosyalar atlanabilir.") + "\n" + L.T("Yönetici olarak yeniden başlat");
        Hint(box, note);
        box.AccessibleDescription = note;
        box.Visible = !elevated;
        return box;
    }

    static void Hint(Control control, string text)
    {
        var hint = new ToolTip();
        hint.SetToolTip(control, text);
        control.Disposed += (_, _) => hint.Dispose();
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

    readonly FlowLayoutPanel protectionStrip = Bar();
    readonly Label protectionText = new()
    {
        AutoSize = true, MaximumSize = new Size(535, 0), Margin = new Padding(0, 6, 8, 4), ForeColor = Theme.Warn,
    };
    Button protectionAction = null!;

    Control BuildProtectionStrip()
    {
        protectionStrip.Controls.Add(protectionText);
        protectionStrip.Controls.Add(protectionAction = Btn("", ReviewProtection));
        protectionStrip.Visible = false;
        return protectionStrip;
    }

    void ShowProtectionState()
    {
        autoMeasure.Enabled = memory.CanProcess && !Locked;
        protectionText.Text = memory.Warning;
        protectionAction.Text = memory.NeedsReview ? L.T("Listeyi doğrula") : L.T("Yeniden dene");
        protectionAction.Visible = !memory.Unavailable && !memory.IsStale;
        protectionStrip.Visible = !memory.CanProcess;
        UpdateIdleStrip();
    }

    void ReviewProtection()
    {
        if (busy) return;
        if (memory.NeedsReview)
        {
            if (tabs.SelectedIndex != 3) { tabs.SelectedIndex = 3; return; }
            if (!Ask(L.F("Korunanlar listesinde {0} özel klasör var. Bu listeyi kaydedip işlemlere devam etmek istiyor musun?", memory.Excluded.Count))) return;
            memory.ConfirmProtection();
        }
        else memory.Save();
        ShowProtectionState();
        FillProtected();
        FillSuggestions();
    }

    // ---------------------------------------------------------------- update

    readonly FlowLayoutPanel updateStrip = Bar();
    readonly Label updateText = new() { AutoSize = true, Margin = new Padding(0, 8, 10, 0), ForeColor = Theme.Link };
    Release? offered;
    bool updating, offerOpen;

    Control BuildUpdateStrip()
    {
        updateStrip.Margin = new Padding(3, 0, 3, 4);
        updateStrip.Visible = false;
        updateText.Font = new Font(Font, FontStyle.Bold);
        updateStrip.Controls.Add(updateText);
        updateStrip.Controls.Add(Btn(L.T("Güncelle"), () => _ = InstallUpdate()));
        updateStrip.Controls.Add(Btn(L.T("Sürüm notları"), () => { if (offered != null) Updater.Open(offered.Page); }, idleOnly: false));
        updateStrip.Controls.Add(Btn(L.T("Sonra"), () => updateStrip.Visible = offerOpen = false, idleOnly: false));
        return updateStrip;
    }

    /// <summary>The language and the theme, side by side: they name themselves. The guide is beside them, in sight without scrolling.</summary>
    Control BuildLook()
    {
        FlowLayoutPanel bar = Bar();
        void Put(string title, ThemedCombo box, bool first)
        {
            bar.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(first ? 0 : 14, 7, 4, 0) });
            Hint(box, title.TrimEnd(':'));
            box.AccessibleName = title.TrimEnd(':');
            bar.Controls.Add(box);
        }
        language.Items.AddRange([.. L.Languages.Select(l => l.Name)]);
        language.SelectedIndex = Array.FindIndex(L.Languages, l => l.Code == L.Code);
        Chosen(language, ChangeLanguage);
        theme.Items.AddRange([.. Theme.Choices.Select(c => L.T(c.Name))]);
        theme.Width = OptionWidth(theme, 16);
        theme.SelectedIndex = Math.Max(0, Array.FindIndex(Theme.Choices, c => c.Code == memory.Theme));
        Chosen(theme, ChangeTheme);
        Put(L.T("Dil:"), language, true);
        Put(L.T("Tema:"), theme, false);
        Button guide = guideButton = Btn(Guide.Title, ShowGuide, idleOnly: false);
        guide.Margin = guide.Margin with { Left = 14 };
        bar.Controls.Add(guide);
        bar.Controls.Add(Btn(Tour.Start, () => StartTour(), idleOnly: false));
        return bar;
    }

    /// <summary>The update check, the support page, the licences and the way out.</summary>
    Control BuildAbout()
    {
        FlowLayoutPanel bar = Bar();
        Button check = Btn(L.T("Güncellemeye bak"), () => _ = CheckUpdate(manual: true), idleOnly: false);
        Hint(check, $"RomRedux {Updater.CurrentText}\n{Updater.ReleasesPage}");
        Button support = Btn(L.T("Geliştiriciyi destekle"), () => Updater.Open(Updater.SupportPage), idleOnly: false);
        Hint(support, Updater.SupportPage);
        bar.Controls.AddRange([check, support, Btn(L.T("Lisanslar"), ShowNotices, idleOnly: false)]);
        if (memoryFile == null && Moving.Possible(MovePlan)) bar.Controls.Add(Btn(Moving.Option, () => _ = MoveIn(first: false)));
        bar.Controls.Add(Btn(Uninstall.Option, () => _ = RemoveSelf()));
        checkNote.TextChanged += (_, _) => checkNote.Visible = checkNote.Text.Length > 0;
        return bar;
    }

    // Moving through the open list with the arrow keys chooses nothing yet.
    static void Chosen(ComboBox box, Action change)
    {
        box.SelectedIndexChanged += (_, _) => { if (!box.DroppedDown) change(); };
        box.DropDownClosed += (_, _) => change();
    }

    readonly Words checkNote = new()
    {
        Visible = false, Margin = Padding.Empty, ForeColor = Theme.Muted,
    };

    // TextRenderer returns physical pixels. The form will scale these design widths once more on load.
    int OptionWidth(ComboBox box, int padding)
    {
        int text = box.Items.Cast<string>().Max(s => TextRenderer.MeasureText(s, Font).Width);
        return (int)Math.Ceiling((text + SystemInformation.VerticalScrollBarWidth) * 96.0 / DeviceDpi) + padding;
    }

    /// <summary>Kept and shown at once, in this window.</summary>
    void ChangeTheme()
    {
        string code = Theme.Choices[theme.SelectedIndex].Code;
        if (code == memory.Theme) return;
        memory.Theme = code;
        SaveProfile();
        // The box's own event is still running.
        BeginInvoke(() => Theme.Change(this, code));
    }

    void ChangeLanguage()
    {
        string code = L.Languages[language.SelectedIndex].Code;
        if (code == L.Code && memory.Language is { Length: > 0 }) return;
        bool shown = code == L.Code;
        memory.Language = code;
        SaveProfile();
        if (!shown) BeginInvoke(() => Rebuild(next => next.language));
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
            if (IsDisposed) return;
        }
        catch (UpdateLimitException e)
        {
            if (IsDisposed) return;
            checkNote.Text = CheckFailed(e);
            if (manual) Tell(checkNote.Text);
            return;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (IsDisposed) return;
            checkNote.Text = CheckFailed(e);
            if (manual) Tell(L.T("GitHub'a ulaşılamadı; internet bağlantısını sonra yeniden dene.\n\n") + e.Message);
            return;
        }
        checkNote.Text = "";
        if (latest == null || !Updater.IsNewer(latest))
        {
            updateStrip.Visible = offerOpen = false;
            if (manual) Tell(L.F("GitHub'da RomRedux {0} sürümünden daha yeni bir sürüm yok.", Updater.CurrentText));
            return;
        }
        ShowOffer(latest);
    }

    void ShowOffer(Release release)
    {
        offered = release;
        updateText.Text = L.F("Yeni sürüm var: RomRedux {0} (bu kopya {1}).", release.Version.ToString(3), Updater.CurrentText);
        updateStrip.Visible = offerOpen = true;
    }

    async Task InstallUpdate()
    {
        if (offered is not { } release || updating) return;
        if (busy)
        {
            Tell(L.T("Önce süren işlemin bitmesini bekle."));
            return;
        }
        if (Updater.CannotInstall(release) is { } why)
        {
            if (Ask(why + L.T("\n\nİndirme sayfası tarayıcıda açılsın mı?"))) Updater.Open(release.Page);
            return;
        }
        if (!Ask(L.F("RomRedux {0} GitHub'dan indirilip kurulsun mu?\n\nUygulama kapanıp yeni sürümle yeniden açılır. Liste, hafıza ve Korunanlar olduğu gibi kalır; dosyalara dokunulmaz.", release.Version.ToString(3))))
            return;
        updating = true;
        SetBusy(true);
        progress.Style = ProgressBarStyle.Blocks;
        string head = L.F("RomRedux {0} indiriliyor", release.Version.ToString(3));
        updateText.Text = progressText.Text = head + "…";
        var report = new Progress<double>(f =>
        {
            progress.Value = (int)Math.Clamp(f * progress.Maximum, 0, progress.Maximum);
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
            if (Ask(L.T("Güncelleme tamamlanamadı.\n\n") + e.Message +
                L.T("\n\nİndirme sayfası tarayıcıda açılsın mı?"))) Updater.Open(release.Page);
            return;
        }
        updating = false;
        SetBusy(false);
        HandOver();
    }

    // The empty list has its own drop area. Keep the first decision independent of the compression method.
    Control BuildWelcome()
    {
        var center = Grid(new RowStyle(SizeType.Percent, 50), Auto, Auto, Auto, Auto, Auto, new RowStyle(SizeType.Percent, 50));
        center.AutoScroll = true;
        center.BackColor = Theme.Soft;
        center.Paint += (_, e) =>
        {
            if (center.Width < 30 || center.Height < 30) return;
            using var pen = new Pen(Theme.Line, 1.5f) { DashPattern = [5, 4] };
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int radius = center.LogicalToDeviceUnits(12);
            e.Graphics.DrawRoundedRectangle(pen, Rectangle.Inflate(center.ClientRectangle, -5, -5), new Size(radius, radius));
        };
        using var icon = new Icon(Icon!, 48, 48);
        var cube = new PictureBox
        {
            Image = icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(48, 48), Anchor = AnchorStyles.None, Margin = new Padding(0, 0, 0, 12),
        };
        cube.Disposed += (_, _) => cube.Image?.Dispose();
        center.Controls.Add(cube, 0, 1);
        center.Controls.Add(new Words
        {
            Text = L.T("Ne kadar yer açabilirsin?"), Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            Anchor = AnchorStyles.None, Margin = new Padding(0, 0, 0, 8),
        }, 0, 2);
        center.Controls.Add(new Words
        {
            Text = L.T("Başlamak için birini seç. Klasör ve dosyaları buraya sürükleyebilirsin de."),
            Anchor = AnchorStyles.None, ForeColor = Theme.Muted,
        }, 0, 3);
        // Each way to begin says beside it when it is the right one.
        var ways = Building(new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 2,
            Anchor = AnchorStyles.None, Margin = new Padding(0, 16, 0, 8),
        });
        ways.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ways.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Way(int row, Button button, string when)
        {
            button.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            button.Margin = new Padding(0, 4, 12, 4);
            ways.Controls.Add(button, 0, row);
            ways.Controls.Add(new Words { Text = when, MaximumSize = new Size(440, 0), Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 0, 4) }, 1, row);
        }
        Way(0, Btn(L.T("Bilgisayarı tara"), () => { tabs.SelectedIndex = 1; _ = RunScanAsync(); }, primary: true),
            L.T("Nereden başlayacağını bilmiyorsan bunu seç. Büyük klasörleri bulur ve ne kadar yer açacaklarını yazar."));
        Way(1, Btn(Tour.Name, () => StartTour(), idleOnly: false), L.T("İlk kez kullanıyorsan bunu seç. Nereye basacağını pencerenin üzerinde sırayla gösterir."));
        center.Controls.Add(ways, 0, 4);
        center.Controls.Add(new Words
        {
            Text = L.F("Ardından kazancı görür, yöntem seçer ve “{0}” düğmesine basarsın. O ana kadar hiçbir dosya değişmez.", L.T("Sıkıştır")),
            Anchor = AnchorStyles.None, ForeColor = Theme.Muted, Margin = new Padding(0, 4, 0, 12),
        }, 0, 5);
        return center;
    }

    static TableLayoutPanel Pair(Control left, Control right)
    {
        var strip = Grid(Auto);
        strip.AutoSize = true;
        strip.Margin = Padding.Empty;
        strip.ColumnCount = 2;
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        strip.Controls.Add(left, 0, 0);
        strip.Controls.Add(right, 1, 0);
        return strip;
    }

    Control BuildReadingOptions()
    {
        readingNote.ForeColor = Theme.Muted;
        readingNote.TextAlign = ContentAlignment.MiddleRight;
        var strip = Grid(Auto);
        strip.AutoSize = true;
        strip.Margin = new Padding(0, 0, 0, 6); // the space the buttons beside it keep below themselves
        strip.Controls.Add(readingNote, 0, 0);
        return strip;
    }

    CheckBox BuildAutoMeasure()
    {
        autoMeasure.Text = L.T("Açılışta ölç");
        autoMeasure.Checked = memory.MeasureOnStartup;
        autoMeasure.AutoSize = true;
        autoMeasure.CheckedChanged += (_, _) =>
        {
            bool enabled = autoMeasure.Checked;
            if (enabled == memory.MeasureOnStartup) return;
            if (Locked || !memory.CanProcess) { autoMeasure.Checked = memory.MeasureOnStartup; return; }
            memory.MeasureOnStartup = enabled;
            if (!SaveProfile())
            {
                memory.MeasureOnStartup = !enabled;
                autoMeasure.Checked = !enabled;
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
        foreach (ListViewItem row in targets.Items)
            if (preview.IsMissing((string)row.Tag!)) SetStatus(row, Unmeasured);
    }

    void ShowSaved(ListViewItem row, Measurement entry)
    {
        long saved = entry.Size - entry.Disk;
        row.SubItems[1].Text = Fmt.Bytes(entry.Size);
        row.SubItems[2].Text = Fmt.Bytes(entry.Disk);
        row.SubItems[3].Text = saved > 0 ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, entry.Size)})" : "–";
        SetStatus(row, SelectionPreview.Status(entry));
    }

    Control BuildSelectionBar()
    {
        var metrics = Bar();
        metrics.WrapContents = false;
        var hints = new ToolTip();
        metrics.Disposed += (_, _) => hints.Dispose();
        void Value(string title, Label value, string? hint = null)
        {
            var pair = Grid(Auto, Auto);
            pair.AutoSize = true;
            pair.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pair.Dock = DockStyle.None;
            pair.Margin = new Padding(0, 0, 22, 0);
            pair.ColumnStyles[0].SizeType = SizeType.AutoSize;
            var caption = new Label { Text = title, AutoSize = true, ForeColor = Theme.Muted, Margin = Padding.Empty };
            pair.Controls.Add(caption, 0, 0);
            value.TextChanged += (_, _) => value.AccessibleName = $"{title} {value.Text}";
            if (hint != null)
            {
                hints.SetToolTip(caption, hint);
                hints.SetToolTip(value, hint);
                value.AccessibleDescription = hint;
            }
            value.Font = new Font(Font, FontStyle.Bold);
            value.AutoSize = true;
            value.Margin = new Padding(0, 2, 0, 0);
            pair.Controls.Add(value, 0, 1);
            metrics.Controls.Add(pair);
        }
        Value(L.T("İşaretli"), selectedCount, SelectionPreview.CheckHint);
        Value(L.T("Toplam boyut"), totalSize, SelectionPreview.SizeHint);
        Value(L.T("Diskte"), diskSize, SelectionPreview.DiskHint);
        Value(L.T("Tahmini kazanç"), estimatedGain, SelectionPreview.GainHint);
        measure = Btn(L.T("Ölç"), () => Start("measure"));
        decompress = Btn(L.T("Geri aç"), () => Decompress(CheckedPaths()));
        compress = Btn(L.T("Sıkıştır"), () => Start("compress"), primary: true);
        var actions = Bar();
        actions.WrapContents = false;
        actions.Margin = new Padding(0, 3, 0, 0);
        actions.Controls.AddRange([measure, decompress, compress, pause, stop]);
        foreach (Control button in actions.Controls) button.Anchor = AnchorStyles.None;
        diskShare.ForeColor = Theme.Muted;
        diskShare.Margin = new Padding(0, 2, 0, 0);
        hints.SetToolTip(diskShare, SelectionPreview.ShareHint);
        var strip = Grid(Auto, Auto);
        strip.AutoSize = true;
        strip.Margin = Padding.Empty;
        strip.Controls.Add(Pair(metrics, actions), 0, 0);
        strip.Controls.Add(diskShare, 0, 1);
        strip.BackColor = Theme.Soft;
        strip.Padding = new Padding(10, 5, 4, 3);
        return strip;
    }

    Control BuildCompressPage()
    {
        var outputRow = new RowStyle(SizeType.Absolute, 0);
        var methodRow = new RowStyle(SizeType.Absolute, 0);
        TableLayoutPanel page = Grid(methodRow, Auto, Fill, Auto, Auto, Auto, Auto, outputRow);

        var list = Bar();
        list.WrapContents = false;
        list.Controls.Add(Btn(L.T("Klasör ekle"), AddFolder));
        list.Controls.Add(Btn(L.T("Dosya ekle"), AddFile));
        list.Controls.Add(remove = Btn(L.T("Listeden kaldır"), RemoveSelected));
        list.Controls.Add(removeMissing = Btn(L.T("Bulunamayanları kaldır"), () => _ = RemoveMissing()));
        removeMissing.Visible = false;
        list.Controls.Add(adminStrip = BuildAdminStrip());
        foreach (var (_, label) in Algorithms) algorithm.Add(label);
        int saved = Array.FindIndex(Algorithms, a => a.Value.ToString() == memory.Algorithm);
        preview.Method = Algorithms[Math.Max(0, saved)].Value;
        // No card is marked at the start: the method is the user's choice, not a default one.
        algorithm.SelectedIndex = preview.Chosen ? Math.Max(0, saved) : -1;
        algorithm.SelectedIndexChanged += (_, _) =>
        {
            if (algorithm.SelectedIndex < 0) return;
            preview.Method = Algorithms[algorithm.SelectedIndex].Value;
            preview.Chosen = true;
            memory.Algorithm = preview.Method.ToString();
            foreach (var (path, status) in preview.ScanRows())
                if (Row(path) is { } row) SetStatus(row, status);
            RefreshSelection();
            FillSuggestions();
            SaveProfile();
        };
        methodPanel = BuildMethodPanel();
        selectionBar = BuildSelectionBar();
        readingOptions = BuildReadingOptions();
        TableLayoutPanel tools = Grid(Auto);
        tools.AutoSize = true;
        tools.Margin = Padding.Empty;
        tools.ColumnCount = 2;
        tools.ColumnStyles.Insert(0, new ColumnStyle(SizeType.AutoSize));
        tools.Controls.Add(list, 0, 0);
        tools.Controls.Add(readingOptions, 1, 0);
        toolbar = tools;
        // Without room for the note beside it, the reason on the administrator button stays in its tooltip only.
        string reason = adminStrip.Text;
        void FitAdmin()
        {
            if (elevated || !tools.IsHandleCreated) return;
            adminStrip.Text = reason;
            int note = TextRenderer.MeasureText(readingNote.Text, readingNote.Font).Width + readingNote.Margin.Horizontal;
            if (list.GetPreferredSize(Size.Empty).Width + list.Margin.Horizontal + note > tools.ClientSize.Width)
                adminStrip.Text = reason[..reason.IndexOf(':')].TrimEnd();
        }
        tools.SizeChanged += (_, _) => FitAdmin();
        readingNote.TextChanged += (_, _) => FitAdmin();
        removeMissing.VisibleChanged += (_, _) => FitAdmin();

        targets.Columns.Add(L.T("Klasör / dosya"), 340);
        targets.Columns.Add(L.T("Boyut"), 90, HorizontalAlignment.Right);
        targets.Columns.Add(L.T("Diskte"), 90, HorizontalAlignment.Right);
        targets.Columns.Add(L.T("Kazanç"), 140, HorizontalAlignment.Right);
        targets.Columns.Add(L.T("Durum"), 190);
        targets.Columns.Add(L.T("Son sıkıştırma"), 120);
        targets.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        DateTime example = DateTime.Now;
        ListColumns.Attach(targets, [0, 76, 80, 128, 138, 122], 4, SelectionPreview.StatusAt(example), Date(example));
        targets.ItemCheck += (_, e) => { if (busy && !measuring) e.NewValue = e.CurrentValue; };
        targets.ItemChecked += (_, _) => RefreshSelection();
        targets.SelectedIndexChanged += (_, _) => remove.Enabled = !busy && targets.SelectedItems.Count != 0;
        var host = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(targets);
        host.Controls.Add(welcome = BuildWelcome());
        foreach (Control surface in new[] { welcome, targets })
        {
            surface.AllowDrop = true;
            surface.DragEnter += (_, e) =>
            {
                if (!busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
            };
            surface.DragDrop += (_, e) =>
            {
                if (!busy && e.Data?.GetData(DataFormats.FileDrop) is string[] paths) AddTargets(paths);
            };
        }

        Control[] parts = [methodPanel, toolbar, host, selectionBar, progress, progressText, currentFile, result];
        for (int i = 0; i < parts.Length; i++) page.Controls.Add(parts[i], 0, i);
        currentFile.Visible = result.Visible = false;
        currentFile.TextChanged += (_, _) => currentFile.Visible = currentFile.Text.Length != 0;
        result.TextChanged += (_, _) =>
        {
            result.Visible = result.TextLength != 0;
            page.PerformLayout();
        };
        page.Layout += (_, _) =>
        {
            methodRow.Height = targets.Items.Count == 0 ? 0 : algorithm.Measure(page.ClientSize.Height) + methodPanel.Margin.Vertical;
            int space = page.ClientSize.Height - (int)methodRow.Height - toolbar.Height - selectionBar.Height
                - (busy ? progress.Height + progressText.Height : 0)
                - (currentFile.Text.Length > 0 ? currentFile.Height + currentFile.Margin.Vertical : 0);
            outputRow.Height = result.TextLength == 0 ? 0
                : Math.Clamp(space - LogicalToDeviceUnits(140), LogicalToDeviceUnits(58), LogicalToDeviceUnits(124));
        };
        return page;
    }

    Control BuildMethodPanel()
    {
        var room = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 6) };
        room.Controls.Add(algorithm);
        room.Layout += (_, _) => algorithm.Fit(room.ClientRectangle);
        return room;
    }

    Control BuildSuggestPage()
    {
        TableLayoutPanel page = Grid(Auto, Auto, Auto, Fill, Auto, Auto);
        page.Controls.Add(new Words
        {
            Text = L.T("Yukarıdan taranacak diskleri işaretle. Tarama onlardaki büyük klasörlere bakar ve dosya örnekleriyle seçili yöntemin kazancını tahmin eder. Dosyaları değiştirmez, korunan klasörlere girmez."),
            Margin = new Padding(0, 0, 0, 6),
        }, 0, 0);

        FlowLayoutPanel bar = Bar();
        Button scan = scanButton = Btn(L.T("Bilgisayarı tara"), () => _ = RunScanAsync());
        scan.Font = new Font(Font, FontStyle.Bold);
        bar.Controls.Add(scan);
        bar.Controls.Add(stopScan);
        bar.SetFlowBreak(stopScan, true);
        bar.Controls.Add(Btn(L.T("Tüm önerilenleri seç"), CheckAdvised));
        bar.Controls.Add(Btn(L.T("Seçimi temizle"), UncheckSuggestions));
        bar.Controls.Add(Btn(L.T("İşaretlileri listeye ekle"), AddSuggested));
        bar.Controls.Add(Btn(L.T("İşaretlileri korunanlara al"), ProtectSuggested));

        scanSummary.Font = new Font(Font, FontStyle.Bold);
        int[] widths = [320, 90, 95, 140, 325];
        for (int i = 0; i < SuggestTitles.Length; i++)
            suggestions.Columns.Add(SuggestTitles[i], widths[i], i is 1 or 2 or 3 ? HorizontalAlignment.Right : HorizontalAlignment.Left);
        ListColumns.Attach(suggestions, [0, 76, 94, 146, 230], 4);
        suggestions.ColumnClick += (_, e) => SortSuggestions(e.Column);
        suggestions.ItemChecked += (_, _) => ShowPicked();
        pickSummary.Font = new Font(Font, FontStyle.Bold);

        page.Controls.Add(bar, 0, 1);
        page.Controls.Add(scanSummary, 0, 2);
        page.Controls.Add(suggestions, 0, 3);
        page.Controls.Add(pickSummary, 0, 4);
        page.Controls.Add(scanStatus, 0, 5);
        return page;
    }

    readonly SavingsChart chart = new();
    readonly Label chartCaption = Line();
    readonly ThemedCombo chartPeriod = new();
    readonly ThemedCombo chartMode = new();
    readonly ThemedCombo repeat = new();
    Control chartBar = null!;

    void UpdateChart()
    {
        chartBar.Visible = memory.History.Count > 0;
        chart.Data.Update(memory.History, DateTime.Today, chartPeriod.SelectedIndex, chartMode.SelectedIndex == 1);
        chart.Visible = chart.Data.Points.Length > 0;
        chart.RefreshCaption();
    }

    Control BuildHistoryPage()
    {
        TableLayoutPanel page = Grid(Auto, Auto, Auto, Auto, Fill, Auto);
        chartMode.Items.AddRange(Savings.Modes);
        chartPeriod.Items.AddRange(Savings.RangeNames);
        chartMode.SelectedIndex = 0;
        chartPeriod.SelectedIndex = 3;
        chartMode.AccessibleName = L.T("Grafik");
        chartPeriod.AccessibleName = L.T("Dönem");
        chartPeriod.SelectedIndexChanged += (_, _) => UpdateChart();
        chartMode.SelectedIndexChanged += (_, _) => UpdateChart();
        chartPeriod.Width = Math.Max(102, OptionWidth(chartPeriod, 16));
        chartMode.Width = Math.Max(168, OptionWidth(chartMode, 16));
        var filters = Bar();
        filters.WrapContents = false;
        filters.Controls.AddRange([chartMode, chartPeriod]);
        chartCaption.Font = new Font(Font, FontStyle.Bold);
        chart.Changed += () => chartCaption.Text = chart.Data.Caption;
        var tip = new ToolTip();
        tip.SetToolTip(chart, Savings.Instructions);
        chart.AccessibleDescription = Savings.Instructions;
        chart.Disposed += (_, _) => tip.Dispose();
        chartBar = Pair(chartCaption, filters);

        history.BeforeExpand += (_, e) => OpenNode(e.Node!);
        var undo = new ToolStripMenuItem(L.T("Seçileni geri aç"), null, (_, _) => UndoFromHistory());
        var menu = new ContextMenuStrip { ShowImageMargin = false, Font = Font };
        menu.Items.Add(undo);
        menu.Opening += (_, e) =>
        {
            e.Cancel = PickedEntries().Count == 0;
            undo.Enabled = !busy;
        };
        // A right click means the record under it; on empty space it means none.
        history.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right) history.SelectedNode = history.GetNodeAt(e.Location); };
        history.ContextMenuStrip = menu;
        history.Disposed += (_, _) => menu.Dispose();

        FlowLayoutPanel bar = Bar();
        bar.Margin = new Padding(0, 6, 0, 0);
        bar.Controls.Add(Btn(L.T("Kaydı sil"), DeleteHistoryEntry));
        bar.Controls.Add(Btn(L.T("Geçmişi temizle"), ClearHistory));
        var review = spaceReview = Btn(SpaceReview.Title, () => _ = OpenReview());
        var hint = new ToolTip();
        hint.SetToolTip(review, SpaceReview.Hint);
        review.AccessibleDescription = SpaceReview.Hint;
        review.Disposed += (_, _) => hint.Dispose();
        bar.Controls.Add(review);
        bar.Controls.Add(stopReview);

        page.Controls.Add(historySummary, 0, 0);
        page.Controls.Add(watchLine, 0, 1);
        page.Controls.Add(chartBar, 0, 2);
        page.Controls.Add(chart, 0, 3);
        page.Controls.Add(history, 0, 4);
        page.Controls.Add(bar, 0, 5);
        // Two small files are read, and only while this page is in front.
        var refresh = new System.Windows.Forms.Timer { Interval = 10000 };
        refresh.Tick += (_, _) => UpdateWatchLine();
        tabs.SelectedIndexChanged += (_, _) => UpdateWatchLine();
        Activated += (_, _) => UpdateWatchLine();
        refresh.Start();
        watchLine.Disposed += (_, _) => refresh.Dispose();
        return page;
    }

    /// <summary>Whether the folders are being watched, and how many changed since they were last looked at.</summary>
    void UpdateWatchLine()
    {
        if (busy || !historySummary.Visible || WindowState == FormWindowState.Minimized) return;
        string text = memory.CanProcess ? new LastReview(memory, memory.Targets).WatchLine : "";
        if (watchLine.Text != text) watchLine.Text = text;
        watchLine.Visible = text.Length > 0;
    }

    Control BuildProtectedPage()
    {
        TableLayoutPanel page = Grid(Auto, Fill, Auto);
        page.Controls.Add(new Words
        {
            Text = L.T("Bu klasörlere hiçbir işlem girmez; seçilen bir klasörün içinde olsalar bile atlanırlar. Sabit olanlar kaldırılamaz."),
            Margin = new Padding(0, 0, 0, 6),
        }, 0, 0);
        excluded.Columns.Add(L.T("Klasör"));
        excluded.Columns.Add(L.T("Diskte"), 0, HorizontalAlignment.Right);
        void Fit()
        {
            int size = excluded.LogicalToDeviceUnits(110);
            excluded.Columns[1].Width = size;
            excluded.Columns[0].Width = Math.Max(size, excluded.ClientSize.Width - size);
        }
        excluded.HandleCreated += (_, _) => Fit();
        excluded.ClientSizeChanged += (_, _) => Fit();
        tabs.SelectedIndexChanged += (_, _) => ReadProtectedSizes();
        HandleCreated += (_, _) =>
        {
            ReadProtectedSizes();
            if (diskShare.Text.Length != 0) ReadSizes(FolderSizes.Unread(Shielded));
        };
        page.Controls.Add(excluded, 0, 1);
        FlowLayoutPanel bar = Bar();
        bar.Margin = new Padding(0, 6, 0, 0);
        bar.Controls.Add(Btn(L.T("Klasör ekle"), AddProtected));
        bar.Controls.Add(Btn(L.T("Kaldır"), RemoveProtected));
        page.Controls.Add(bar, 0, 2);
        return page;
    }

    readonly CheckBox background = new ThemedCheck { AutoSize = true },
        shellMenu = new ThemedCheck { AutoSize = true };

    /// <summary>What stays set, under the name of the page it belongs to. Each says in plain sight what it does.</summary>
    Control BuildSettingsPage(MainForm? from)
    {
        TableLayoutPanel page = Grid();
        page.Dock = DockStyle.Top;
        page.AutoSize = true;
        var notes = new List<Words>();
        void Put(Control part)
        {
            page.RowStyles.Add(Auto);
            page.Controls.Add(part, 0, page.RowCount++);
        }
        void Section(string title) => Put(new Label
        {
            Text = title, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, notes.Count == 0 ? 2 : 12, 0, 4),
        });
        void Setting(Control control, string note)
        {
            control.Margin = new Padding(3, 0, 0, 2);
            control.AccessibleDescription = note;
            Put(control);
            var text = new Words { Text = note, ForeColor = Theme.Muted, Margin = new Padding(0, 0, 0, 8) };
            notes.Add(text);
            Put(text);
        }

        background.Text = Background.Option;
        background.Checked = from == null ? Autostart.Current() : from.background.Checked;
        background.CheckedChanged += (_, _) => SetBackground(background.Checked);
        shellMenu.Text = ShellMenu.Option;
        shellMenu.Checked = from == null ? ShellMenu.Current() : from.shellMenu.Checked;
        shellMenu.CheckedChanged += (_, _) => SetShellMenu(shellMenu.Checked);
        repeat.AccessibleName = L.T("Yeniden sıkıştır");
        repeat.Items.AddRange(Schedule.Choices);
        repeat.Width = OptionWidth(repeat, 16);
        // Asking Windows' scheduler starts a program; the window being replaced already knows.
        repeat.SelectedIndex = from?.repeat.SelectedIndex ?? (int)Schedule.Current();
        repeat.SelectedIndexChanged += (_, _) => SetRepeat(repeat);

        Section(L.T("Genel"));
        Put(BuildLook());
        Setting(background, Background.Hint);
        Setting(shellMenu, ShellMenu.Hint);
        Section(L.T("Sıkıştır"));
        Setting(BuildAutoMeasure(), SelectionPreview.AutoHint);
        Section(L.T("Hafıza"));
        Setting(BuildIdleOption(), IdleSavings.Hint);
        Setting(BuildWatchOption(), FolderWatch.Hint);
        Setting(repeat, Recompress.Hint);
        Section(TempFiles.Title);
        tempSize.Text = TempFiles.Text;
        notes.Add(tempSize);
        Put(tempSize);
        Setting(Btn(TempFiles.Clean, TempFiles.Open, idleOnly: false), TempFiles.Hint);
        tabs.SelectedIndexChanged += (_, _) => ReadTempSize();
        HandleCreated += (_, _) => ReadTempSize();
        Activated += (_, _) => ReadTempSize(); // back from Windows' page
        Section(FileKinds.Title);
        var lead = new Words { Text = FileKinds.Lead, ForeColor = Theme.Muted, Margin = new Padding(0, 0, 0, 8) };
        notes.Add(lead);
        Put(lead);
        var kinds = new KindsTable(new Font(Font, FontStyle.Bold));
        Put(kinds);
        // Always last: the update check, the support page, the licences and the way out.
        Section($"RomRedux {Updater.CurrentText}");
        Put(BuildAbout());
        notes.Add(checkNote);
        Put(checkNote);

        var scroll = Building(new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Surface });
        scroll.Controls.Add(page);
        scroll.ClientSizeChanged += (_, _) =>
        {
            var most = new Size(Math.Max(200, scroll.ClientSize.Width - 6), 0);
            if (checkNote.MaximumSize == most) return;
            page.SuspendLayout(); // one layout for all the notes, not one for each
            foreach (Words note in notes) note.MaximumSize = most;
            kinds.Fit(most.Width);
            page.ResumeLayout();
        };
        return scroll;
    }

    readonly Words tempSize = new() { Margin = new Padding(0, 0, 0, 4) };

    /// <summary>Counted when the Settings page comes into view, and again after a visit to Windows' page.</summary>
    void ReadTempSize()
    {
        if (tabs.SelectedIndex != 4 || !IsHandleCreated || sizing.IsCancellationRequested) return;
        TempFiles.Read(() => Post(w => w.tempSize.Text = TempFiles.Text), sizing.Token);
    }

    bool settingMenu;

    void SetShellMenu(bool on)
    {
        if (settingMenu) return;
        string? why = ShellMenu.Set(on);
        settingMenu = true;
        shellMenu.Checked = ShellMenu.Current();
        settingMenu = false;
        if (why != null) Tell(L.T("Sağ tık menüsü ayarlanamadı:\n\n") + why);
    }

    bool settingBackground;

    void SetBackground(bool on)
    {
        if (settingBackground) return;
        string? why = Autostart.Set(on);
        if (why == null)
        {
            if (on) Background.StartCopy(elevated);
            else if (watchOption.Checked)
            {
                watchOption.Checked = false;
                if (!memory.WatchFolders) Tell(FolderWatch.Ended);
            }
            return;
        }
        settingBackground = true;
        background.Checked = Autostart.Current();
        settingBackground = false;
        Tell(Background.Failed + why);
    }

    // The pixel cube, drawn by tools\Make-Icon.ps1 and packed into the exe.
    internal static Icon LoadIcon()
    {
        using Stream stream = typeof(MainForm).Assembly.GetManifestResourceStream("RomRedux.ico")!;
        return new Icon(stream);
    }

    // ---------------------------------------------------------------- window

    /// <summary>
    /// A row stays picked only until the next click elsewhere. Buttons and boxes leave it alone, as they may be meant for it.
    /// Marks in the check boxes are not touched.
    /// </summary>
    internal void Clicked(Control part, Point at)
    {
        if (part is ButtonBase or ComboBox) return;
        bool emptySpot = part == history && history.GetNodeAt(at) == null;
        // After the click itself: Windows picks the first record when an empty-handed list gets the keyboard.
        BeginInvoke(() =>
        {
            foreach (ListView list in new[] { targets, suggestions, excluded })
                if (list != part && list.SelectedIndices.Count > 0) list.SelectedIndices.Clear();
            if (part == history && !emptySpot || history.SelectedNode == null) return;
            if (history.Focused) tabs.Focus();
            history.SelectedNode = null;
        });
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!value || IsHandleCreated) { base.SetVisibleCore(value); return; }
        ThemedTabs.Once(this, () => base.SetVisibleCore(true));
        PrepareTabs();
    }

    /// <summary>The other tabs are made ready one by one in quiet moments, after the window is on the screen.</summary>
    void PrepareTabs()
    {
        var waiting = new Queue<TabPage>(tabs.TabPages.Cast<TabPage>());
        var quiet = new System.Windows.Forms.Timer { Interval = 60 };
        Disposed += (_, _) => quiet.Dispose();
        quiet.Tick += (_, _) =>
        {
            if (waiting.Count == 0) quiet.Dispose();
            else tabs.Prepare(waiting.Dequeue());
        };
        quiet.Start();
    }

    protected override void OnLoad(EventArgs e)
    {
        foreach (ListView list in new[] { targets, suggestions, excluded })
        {
            var spacing = new ImageList { ImageSize = new Size(1, list.LogicalToDeviceUnits(26)) };
            list.SmallImageList = spacing;
            list.Disposed += (_, _) => spacing.Dispose();
        }
        Theme.Apply(this);
        base.OnLoad(e);
        disks.Scans = memory.Scans;
        disks.Chosen += (root, on) =>
        {
            var before = memory.ScanDisks;
            memory.ScanDisks = new(before) { [root] = on };
            if (SaveProfile()) return;
            memory.ScanDisks = before;
            disks.Reload();
        };
        disks.Choosable = !busy && memory.CanProcess;
        disks.Reload();
        if (StartPosition == FormStartPosition.CenterScreen) FitScreen(Screen.FromControl(this).WorkingArea);
        tick.Start();
    }

    void FitScreen(Rectangle area)
    {
        if (Width <= area.Width && Height <= area.Height) return;
        Size minimum = MinimumSize;
        if (minimum.Width > area.Width || minimum.Height > area.Height)
        {
            // Keep the content usable even if the scaled work area cannot hold the design minimum.
            Size frame = Size - ClientSize;
            AutoScroll = true;
            AutoScrollMinSize = Controls[0].MinimumSize = minimum - frame;
            MinimumSize = new Size(Math.Min(minimum.Width, area.Width), Math.Min(minimum.Height, area.Height));
        }
        int w = Math.Min(Width, area.Width), h = Math.Min(Height, area.Height);
        Bounds = new Rectangle(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == (int)Tray.Call || m.Msg == (int)Tray.Review) Tray.Raise(Handle);
        if (m.Msg == (int)Tray.Review) BeginInvoke(ShowFound);
        if (m.Msg == (int)Tray.Handed && Tray.ReadFolder(m.LParam, memory.ProfileFile) is { } folder)
        {
            m.Result = 1;
            Tray.Raise(Handle);
            OpenFolder(folder);
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (idle.Checking)
        {
            e.Cancel = closeWhenDone = true;
            idle.Cancel();
        }
        else if (busy)
        {
            e.Cancel = true;
            if (!updating && !closeWhenDone && Ask(L.T("İşlem sürüyor. Durdurulup kapatılsın mı?\n\nBiten dosyalar olduğu gibi kalır, yarım dosya olmaz.")))
            {
                closeWhenDone = true;
                StopRun();
            }
        }
        base.OnFormClosing(e);
    }

    bool replaced;

    /// <summary>Closes for another window that takes over; only the user's own closing leaves the copy beside the clock.</summary>
    void HandOver()
    {
        replaced = true;
        Close();
    }

    bool StaysOpen(CloseReason why) => background.Checked && !replaced && why == CloseReason.UserClosing;

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (memoryFile == null && StaysOpen(e.CloseReason) && !Background.Running(memory.ProfileFile)) Background.StartCopy(elevated);
    }

    void Tell(string text) => Message(text, question: false);

    bool Ask(string text) => Message(text, question: true) == DialogResult.Yes;

    DialogResult Message(string text, bool question)
    {
        using var box = new ThemedMessage(this, Title, text, question);
        return box.ShowDialog(this);
    }

    void RestartAsAdmin()
    {
        // The approval refused, the window stays as it is.
        if (RestartAsAdmin([])) HandOver();
    }

    static bool RestartAsAdmin(params string[] args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas" })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    Moving.Plan MovePlan => new() { From = Uninstall.Here(memory.ProfileFile) };

    /// <summary>
    /// Turns this copy from the ZIP into the installed one, after one question. Returns only when it stays as it is;
    /// otherwise the new copy has opened and this one ends.
    /// </summary>
    async Task MoveIn(bool first)
    {
        if (busy) return;
        var plan = MovePlan;
        bool asked = Moving.Asked && first, desktop = asked && Moving.AskedDesktop;
        if (!asked)
        {
            bool yes = Ask(Moving.Question(plan.Home) + (first ? "\n\n" + Moving.Later : ""));
            if (first)
            {
                memory.MoveAsked = true;
                SaveProfile();
            }
            if (!yes) return;
            desktop = Moving.AsksDesktop(plan) && Ask(Moving.DesktopQuestion);
        }
        if (busy) return;
        engine = null;
        idle.Reset();
        updating = true; // the window cannot be closed half way
        SetBusy(true);
        stop.Enabled = stopScan.Enabled = stopReview.Enabled = false;
        progressText.Text = Moving.Working;
        await Updater.Settled; // the update that brought this version may still be putting its files away
        string? why = await Task.Run(() => Uninstall.CloseOthers(plan.From));
        if (why == null && await Task.Run(() => plan.Repeat(plan.From.Exe, plan.From.Exe)) is { } refused)
        {
            if (!elevated && RestartAsAdmin(desktop ? [Moving.Argument, Moving.DesktopArgument] : [Moving.Argument])) Environment.Exit(0);
            why = elevated ? refused : Moving.Refused;
        }
        if (why == null)
        {
            memory.MovedIn = true;
            why = !memory.Save() ? L.T("Kayıtlar taşınamadı.") : await Task.Run(() => Moving.Run(plan, Updater.CurrentText, desktop, (home, exe) =>
            {
                using var check = new Updater.StartupCheck();
                check.Launch(Updater.Current, home, exe);
            }));
            if (why == null)
            {
                List<string> left = await Task.Run(() => Moving.Leave(plan));
                if (left.Count > 0) Tell(Moving.Left(left));
                Environment.Exit(0);
            }
            memory.MovedIn = false;
            memory.Save();
        }
        Uninstall.Stay(memory.ProfileFile);
        updating = false;
        SetBusy(false);
        progressText.Text = L.T("Hazır");
        Tell(Moving.Failed(why));
    }

    /// <summary>
    /// Removes RomRedux from this computer after one question. Until the other copies have ended and the rights are there
    /// nothing is deleted; after that the program ends without another word to its memory.
    /// </summary>
    async Task RemoveSelf()
    {
        if (busy) return;
        if (!Uninstall.Confirmed && !Ask(Uninstall.Question(memory.ProfileFile)))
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
        stop.Enabled = stopScan.Enabled = stopReview.Enabled = false;
        progressText.Text = Uninstall.Working;
        string? why = await Task.Run(() => Uninstall.CloseOthers(place));
        if (why == null && await Task.Run(() => Uninstall.NeedsAdmin(place, elevated)))
        {
            // Asked once already: where Windows opens the window again without the rights, asking on would never end.
            if (!Uninstall.Confirmed && RestartAsAdmin(Uninstall.Argument, Uninstall.ConfirmedArgument))
            {
                Autostart.Forget(); // an administrator may be another user
                ShellMenu.Forget();
                Installed.Forget(place.Home);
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
            Tell(why);
            if (Uninstall.Asked) HandOver();
            return;
        }
        List<string> left = await Task.Run(() => Uninstall.Remove(place));
        Tell(Uninstall.Finished(left, place));
        if (!Uninstall.Finish(place)) Tell(Uninstall.ByHand(place));
        Environment.Exit(0);
    }

    void OnTick(object? sender, EventArgs e)
    {
        if (++ticks % 25 == 0)
        {
            disks.Reload();
            if (idleReady && !busy) _ = CheckIdleAsync();
        }
        if (!busy || engine is not { } eng) return;
        pause.Enabled = eng.CanPause && stop.Enabled;
        var state = activity.Read(eng);
        ProgressBarStyle style = state.PerMille.HasValue ? ProgressBarStyle.Blocks : ProgressBarStyle.Marquee;
        if (progress.Style != style) progress.Style = style;
        if (state.PerMille is int value) progress.Value = value;
        progressText.Text = state.Summary;
        if (reviewing) historySummary.Text = state.Summary;
        currentFile.Text = state.Detail;
        if (scanning) scanStatus.Text = state.Summary + " · " + state.Detail;
    }

    // ---------------------------------------------------------------- the list

    static string Unmeasured => L.T("ölçülmedi");

    ListViewItem NewRow(string path) => new(new[] { path, "–", "–", "–", Unmeasured, LastCompressed(path) }) { Tag = path, Checked = true, ToolTipText = path };

    /// <summary>A target that is not there says so, whatever was last known about it.</summary>
    void SetStatus(ListViewItem row, string status)
    {
        bool gone = preview.IsMissing((string)row.Tag!);
        if (gone) status = SelectionPreview.NotFound;
        row.ForeColor = gone ? Theme.Muted : Theme.Ink;
        row.SubItems[4].Text = status;
        row.ToolTipText = $"{row.Text}\n{status}";
    }

    /// <summary>When the path was last compressed, as the list shows it; opened back since then, it says so.</summary>
    string LastCompressed(string path)
    {
        HistoryEntry? last = memory.History.LastOrDefault(h => string.Equals(h.Path, path, StringComparison.OrdinalIgnoreCase));
        return last == null ? "–" : last.Action == "compress" ? Date(last.When) : L.T("geri açıldı");
    }

    static string Date(DateTime when) => Fmt.When(when);

    ListViewItem? Row(string path) =>
        targets.Items.Cast<ListViewItem>().FirstOrDefault(i => string.Equals((string)i.Tag!, path, StringComparison.OrdinalIgnoreCase));

    List<string> CheckedPaths() => targets.CheckedItems.Cast<ListViewItem>().Select(i => (string)i.Tag!).Where(p => !preview.IsMissing(p)).ToList();

    void RefreshSelection()
    {
        if (changingList) return;
        bool any = targets.Items.Count != 0;
        welcome.Visible = !any;
        targets.Visible = remove.Visible = methodPanel.Visible = any; // the buttons that add stay above the empty list too
        selectionBar.Visible = any || busy && !scanning && !updating;
        var paths = CheckedPaths();
        disks.Prioritize(paths);
        readingOptions.Visible = any && !busy;
        readingNote.Text = paths.Count == 0 ? "" : preview.LeftOutNote(paths) ?? (preview.IncludesHistory(paths) ? SelectionPreview.SavedHint : recentCheck);
        (selectedCount.Text, totalSize.Text, estimatedGain.Text) = preview.Summary(paths, targets.Items.Count, measuring);
        ShowDiskShare(paths);
        algorithm.Show(i => preview.Estimate(paths, measuring, Algorithms[i].Value));
        remove.Enabled = !busy && targets.SelectedItems.Count > 0;
        removeMissing.Visible = preview.Missing > 0;
        removeMissing.Enabled = !busy;
        measure.Enabled = compress.Enabled = decompress.Enabled = !busy && paths.Count > 0;
        measure.Visible = compress.Visible = decompress.Visible = !busy;
        pause.Visible = busy && !scanning && !updating && !idle.Checking;
        stop.Visible = busy && !updating;
        progress.Visible = progressText.Visible = busy;
    }

    /// <summary>Accounts for the whole drive under the totals. The protected folders are read only once this can be shown.</summary>
    void ShowDiskShare(List<string> paths)
    {
        diskSize.Text = preview.DiskText(paths);
        string share = busy ? "" : preview.DiskShare(paths, Shielded);
        // Under the totals there is a whole line for it; beside the count there is none.
        string note = string.Join('\n', new[] { busy ? null : preview.MissingNote, share }.Where(s => !string.IsNullOrEmpty(s)));
        diskShare.Text = note;
        diskShare.Visible = note.Length != 0;
        if (note.Length == 0) return;
        diskShare.Height = LogicalToDeviceUnits(4) + (note.Count(c => c == '\n') + 1) * diskShare.Font.Height;
        if (share.Length != 0) ReadSizes(FolderSizes.Unread(Shielded));
    }

    string[] Shielded => [.. memory.Excluded, .. Engine.BuiltInProtected];

    void InvalidateReadings(IEnumerable<string> paths)
    {
        recentCheck = "";
        foreach (ListViewItem item in targets.Items)
        {
            string path = (string)item.Tag!;
            if (!paths.Any(p => SelectionPreview.Overlap(path, p))) continue;
            preview.Forget(path);
            item.SubItems[1].Text = item.SubItems[2].Text = item.SubItems[3].Text = "–";
            SetStatus(item, Unmeasured);
        }
        RefreshSelection();
    }

    bool SaveTargets()
    {
        memory.Targets = targets.Items.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToList();
        RefreshSelection();
        return SaveProfile();
    }

    /// <summary>Why a path cannot be taken, or null when it can.</summary>
    string? Refusal(string path)
    {
        string? root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return L.T("Ağ yolları desteklenmiyor.");
        try
        {
            string format = new DriveInfo(root).DriveFormat;
            if (format != "NTFS") return L.F("Bu sürücü NTFS değil ({0}); Windows sıkıştırması yalnızca NTFS'te çalışır.", format);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return L.T("Sürücü okunamadı.");
        }
        return memory.CreateEngine().IsProtected(path) ? L.T("Bu yol Korunanlar listesinde.") : null;
    }

    void AddTargets(IEnumerable<string> paths, bool measure = true)
    {
        var added = new List<string>();
        foreach (string raw in paths)
        {
            string path;
            try { path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw)); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (Row(path) != null || (!Directory.Exists(path) && !File.Exists(path))) continue;
            if (Refusal(path) is { } why)
            {
                Tell($"{path}\n\n{why}");
                continue;
            }
            added.Add(path);
        }
        if (added.Count == 0) return;
        added = added.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        changingList = true;
        foreach (string path in added) targets.Items.Add(NewRow(path));
        changingList = false;
        SaveTargets();
        FillSuggestions();
        if (measure) _ = RunAsync("measure", added);
    }

    void AddFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = L.T("Sıkıştırılacak klasörleri seç"), UseDescriptionForTitle = true, Multiselect = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) AddTargets(dialog.SelectedPaths);
    }

    void AddFile()
    {
        using var dialog = new OpenFileDialog { Title = L.T("Sıkıştırılacak dosyaları seç"), Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) AddTargets(dialog.FileNames);
    }

    bool looking;

    /// <summary>Looks, off the window's thread, which targets have gone or come back, and shows it.</summary>
    async Task CheckMissing()
    {
        if (busy || looking) return;
        looking = true;
        try
        {
            List<string> paths = targets.Items.Cast<ListViewItem>().Select(r => (string)r.Tag!).ToList();
            List<string> gone = await Task.Run(() => SelectionPreview.FindMissing(paths));
            if (busy || heir != null || IsDisposed) return;
            List<string> changed = preview.SetMissing(paths.Where(p => Row(p) != null).ToList(), gone);
            if (changed.Count == 0) return;
            var saved = memory.LastReadings().ToList();
            foreach (string path in changed)
            {
                if (Row(path) is not { } row) continue;
                row.SubItems[1].Text = row.SubItems[2].Text = row.SubItems[3].Text = "–";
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
        foreach (ListViewItem row in targets.Items.Cast<ListViewItem>().Where(r => preview.IsMissing((string)r.Tag!)).ToList())
        {
            preview.Drop((string)row.Tag!);
            targets.Items.Remove(row);
        }
        if (targets.Items.Count == 0) result.Clear();
        SaveTargets();
        FillSuggestions();
    }

    void RemoveSelected()
    {
        if (targets.SelectedItems.Count == 0) return;
        foreach (ListViewItem item in targets.SelectedItems.Cast<ListViewItem>().ToList())
        {
            preview.Drop((string)item.Tag!);
            targets.Items.Remove(item);
        }
        if (targets.Items.Count == 0) result.Clear();
        SaveTargets();
        FillSuggestions();
    }

    // ---------------------------------------------------------------- runs

    void Start(string action)
    {
        List<string> paths = CheckedPaths();
        if (paths.Count == 0)
        {
            Tell(L.T("Önce listeden en az bir klasör ya da dosya işaretle."));
            return;
        }
        if (action == "compress" && !preview.Chosen) { Tell(SelectionPreview.ChooseFirst); return; }
        if (action == "compress" && preview.CompressQuestion(paths) is string question && !Ask(question)) return;
        _ = RunAsync(action, paths);
    }

    void Decompress(IReadOnlyList<string> paths)
    {
        paths = SelectionPreview.Roots(paths);
        if (paths.Count == 0)
        {
            Tell(L.T("Önce listeden en az bir klasör ya da dosya işaretle."));
            return;
        }
        if (!Ask(L.F("{0} hedef sıkıştırılmamış haline döndürülecek ve disk yeniden dolacak. Devam edilsin mi?", paths.Count))) return;
        _ = RunAsync("decompress", paths);
    }

    void StopRun()
    {
        idle.Cancel();
        cts?.Cancel();
        stop.Enabled = stopScan.Enabled = stopReview.Enabled = pause.Enabled = false;
    }

    /// <summary>Pauses a measurement, compress or decompress run after the files in hand, or lets it go on.</summary>
    void TogglePause()
    {
        if (engine is not { } eng || !busy) return;
        if (eng.Paused) eng.Resume(); else eng.Pause();
        pause.Text = eng.Paused ? L.T("Devam et") : L.T("Duraklat");
        OnTick(null, EventArgs.Empty);
    }

    void SetBusy(bool on)
    {
        busy = on;
        UpdateIdleStrip();
        autoMeasure.Enabled = !Locked && memory.CanProcess;
        if (on) activity = new Activity(); else Ram.Release();
        foreach (Button button in idleButtons) button.Enabled = !on;
        disks.Choosable = !on && memory.CanProcess;
        algorithm.Enabled = !Locked;
        language.Enabled = theme.Enabled = !on;
        stop.Enabled = stopScan.Enabled = stopReview.Enabled = on;
        pause.Enabled = false;
        pause.Text = L.T("Duraklat");
        progress.Style = on ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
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
            !IdleOffer.StillListed(memory, approved))) { Tell(IdleOffer.Changed); return; }
        if (repeated != null && (action != "compress" || !paths.SequenceEqual(repeated.Select(a => a.Path))))
        { Tell(IdleOffer.Changed); return; }
        measuring = action == "measure";
        if (!measuring) paths = SelectionPreview.Roots(paths);
        // Busy from the first moment: the look for running programs takes a while and a second click must wait for it.
        SetBusy(true);
        cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        if (!measuring)
        {
            var running = await Task.Run(() => Engine.RunningFrom(paths));
            bool go = !token.IsCancellationRequested && (running.Count == 0 || Ask(RunningWarning(running)));
            // Not for folders that are compressed again: there the choice was made before.
            if (go && action == "compress" && approved == null && repeated == null)
            {
                progressText.Text = L.T("Taranıyor");
                Engine guard = memory.CreateEngine();
                try
                {
                    var games = await Task.Run(() => DirectStorage.Find(guard, paths, token));
                    go = !token.IsCancellationRequested && (games.Count == 0 || Ask(DirectStorage.Question(games)));
                }
                catch (OperationCanceledException) { go = false; }
                if (!go) progressText.Text = L.T("Hazır");
            }
            if (!go)
            {
                cts.Dispose();
                cts = null;
                SetBusy(false);
                if (closeWhenDone) Close();
                return;
            }
        }
        Engine eng = engine = memory.CreateEngine();
        Algorithm method = preview.Method;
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
        Dictionary<string, long> freeBefore = measuring ? [] : paths.Select(p => Path.GetPathRoot(p)!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(d => d, FreeOf);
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
                measured = results;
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
                        report.Failed.Add((r.Path, r.Failures.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList()));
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
                    memory.Suggestions.RemoveAll(s => paths.Contains(s.Path, StringComparer.OrdinalIgnoreCase));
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

    /// <summary>The guide by itself, once: at the first start of a new copy, or of the first version that has it.</summary>
    void ShowFirstGuide()
    {
        if (IsDisposed || !memory.CanProcess) return;
        if (!memory.GuideShown)
        {
            memory.GuideShown = true;
            SaveProfile();
            StartTour(AskShellMenu);
            return;
        }
        AskShellMenu();
    }

    void StartTour(Action? after = null)
    {
        if (IsDisposed || tour != null) return;
        int page = after == null ? tabs.SelectedIndex : 0;
        Control root = tabs.Parent!;
        tour = new TourView(root, Font, step => tabs.SelectedIndex = step.Tab, spot => spot switch
        {
            Tour.Spot.Disks => disks.Parent,
            Tour.Spot.Scan => scanButton,
            Tour.Spot.Work => targets.Parent,
            Tour.Spot.History or Tour.Spot.Protected => tabs,
            Tour.Spot.Guide => guideButton.Parent,
            _ => null,
        }, () =>
        {
            tour?.Dispose();
            tour = null;
            tabs.SelectedIndex = page;
            tabs.Focus();
            // After the click is over: a question opened inside it would hold the pressed button.
            if (after != null) BeginInvoke(after);
        }) { Bounds = ClientRectangle, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(tour);
        tour.BringToFront();
        ActiveControl = tour;
    }

    /// <summary>One question in the life of a copy; after that the switch in Settings is the place for it.</summary>
    void AskShellMenu()
    {
        if (IsDisposed || memory.MenuAsked || !memory.CanProcess) return;
        memory.MenuAsked = true;
        SaveProfile();
        if (!shellMenu.Checked && Ask(ShellMenu.Question)) shellMenu.Checked = true;
    }

    // ---------------------------------------------------------------- a folder from Windows' right-click menu

    /// <summary>The folder this program was started for.</summary>
    internal static string? Asked { get; set; }
    readonly Queue<string> foldersAsked = new();
    bool answering;
    List<TargetResult>? measured;
    readonly System.Windows.Forms.Timer waiting = new() { Interval = 300 };

    /// <summary>Takes the folder now, or as soon as the running work or an open question is done. Several are answered one after another.</summary>
    void OpenFolder(string folder)
    {
        if (!foldersAsked.Contains(folder, StringComparer.OrdinalIgnoreCase)) foldersAsked.Enqueue(folder);
        if (busy) result.Text = foldersAsked.Count == 1 ? L.F("{0} sırada: süren iş bitince ölçülecek.", folder)
            : L.F("{0} klasör sırada: süren iş bitince teker teker ölçülecek.", foldersAsked.Count);
        waiting.Start();
    }

    void TakeFolder()
    {
        // Disabled: a dialog of this window is open.
        if (answering || busy || looking || tour != null || idle.Checking || !Tray.Enabled(Handle)) return;
        if (!foldersAsked.TryDequeue(out string? folder)) waiting.Stop();
        else _ = AnswerNext(folder);
    }

    async Task AnswerNext(string folder)
    {
        // The next folder waits for the answer to this one, also between its measurement and the question.
        answering = true;
        try { await AnswerFolder(folder); }
        finally { answering = false; }
    }

    async Task AnswerFolder(string raw)
    {
        tabs.SelectedIndex = 0;
        if (!memory.CanProcess) { foldersAsked.Clear(); ShowProtectionState(); Tell(memory.Warning); return; }
        string path;
        try { path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return; }
        if (!Directory.Exists(path)) { Tell(path + "\n\n" + L.T("Bulunamadı")); return; }
        if (Refusal(path) is { } why) { Tell(path + "\n\n" + why); return; }
        if (Row(path) == null) AddTargets([path], measure: false);
        if (Row(path) is not { } row) return;
        // What is pressed next is meant for this folder, not for whatever else is in the list.
        changingList = true;
        foreach (ListViewItem item in targets.Items) item.Checked = item == row;
        changingList = false;
        row.EnsureVisible();
        RefreshSelection();
        measured = null;
        await RunAsync("measure", [path]);
        if (IsDisposed || heir != null || measured?.FirstOrDefault() is not { } reading) return;
        measured = null;
        HistoryEntry? last = memory.History.LastOrDefault(h => h.Action is "compress" or "decompress" && Within(path, h.Path));
        var (text, ask) = ShellMenu.Answer(reading, preview.Method, preview.Chosen, last?.Action == "compress");
        if (!ask) Tell(text);
        else if (Ask(text)) await RunAsync("compress", [path]);
    }

    static bool Within(string path, string folder) => path.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    void ShowGuide()
    {
        using Form box = GuideDialog();
        box.ShowDialog(this);
    }

    Form GuideDialog()
    {
        var sections = Guide.Sections(memory.ProfileFile);
        var box = new Form
        {
            Text = Guide.Title, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            Font = Font, BackColor = Theme.Canvas, ForeColor = Theme.Ink, Icon = Icon, MinimizeBox = false,
            ClientSize = new Size(Math.Min(ClientSize.Width, LogicalToDeviceUnits(780)),
                Math.Min(ClientSize.Height, LogicalToDeviceUnits(560))),
            MinimumSize = LogicalToDeviceUnits(new Size(480, 290)), Padding = new Padding(12),
        };
        var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = Guide.Contents, Margin = new Padding(0, 0, 12, 0) };
        list.Items.AddRange(sections.Select(s => (object)s.Title).ToArray());
        var title = new Words { Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) };
        var text = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, WordWrap = true, ReadOnly = true, BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.Vertical, MaxLength = 0, Margin = Padding.Empty,
        };
        list.SelectedIndexChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            title.Text = text.AccessibleName = sections[list.SelectedIndex].Title;
            text.Text = sections[list.SelectedIndex].Text.Replace("\n", "\r\n");
            text.Select(0, 0);
        };
        var close = Btn(L.T("Kapat"), box.Close, idleOnly: false);
        close.Anchor = AnchorStyles.Right;
        close.Margin = new Padding(0, 10, 0, 0);
        box.CancelButton = close;
        var page = Grid(Auto, Fill);
        page.Margin = Padding.Empty;
        page.Controls.Add(title, 0, 0);
        page.Controls.Add(text, 0, 1);
        var halves = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        halves.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LogicalToDeviceUnits(210)));
        halves.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        halves.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        halves.Controls.Add(list, 0, 0);
        halves.Controls.Add(page, 1, 0);
        var layout = Grid(Fill, Auto);
        layout.Controls.Add(halves, 0, 0);
        layout.Controls.Add(close, 0, 1);
        box.Controls.Add(layout);
        Theme.Apply(box);
        list.SelectedIndex = 0;
        box.Shown += (_, _) => list.Focus();
        return box;
    }

    void ShowNotices()
    {
        using var box = new Form
        {
            Text = L.T("Lisanslar"), StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            Font = Font, BackColor = Theme.Canvas, ForeColor = Theme.Ink, Icon = Icon, MinimizeBox = false,
            ClientSize = new Size(Math.Min(ClientSize.Width, LogicalToDeviceUnits(780)),
                Math.Min(ClientSize.Height, LogicalToDeviceUnits(560))),
            MinimumSize = LogicalToDeviceUnits(new Size(400, 290)), Padding = new Padding(12),
        };
        box.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, WordWrap = true, ReadOnly = true, BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.Vertical, MaxLength = 0, AccessibleName = box.Text,
            BackColor = Theme.Surface, ForeColor = Theme.Ink,
            // The stored text has bare line feeds; the Windows text box breaks lines only at CR LF.
            Text = Updater.Notices().Replace("\n", "\r\n"),
        });
        Theme.Apply(box);
        box.Shown += (_, _) => ((TextBox)box.Controls[0]).Select(0, 0);
        box.ShowDialog(this);
    }

    Form ReviewDialog(SpaceReview review, LastReview? last = null)
    {
        var box = new Form
        {
            Text = SpaceReview.Title, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            Font = Font, BackColor = Theme.Canvas, ForeColor = Theme.Ink, Icon = Icon,
            ClientSize = new Size(Math.Min(ClientSize.Width, LogicalToDeviceUnits(780)),
                Math.Min(ClientSize.Height, LogicalToDeviceUnits(560))),
            MinimumSize = LogicalToDeviceUnits(new Size(400, 290)), Padding = new Padding(12),
        };
        TextBox Reading(string value, string label) => new()
        {
            Dock = DockStyle.Fill, Multiline = true, WordWrap = true, ReadOnly = true, BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.Vertical, Text = value, AccessibleName = label, TabStop = true, MaxLength = 0,
        };
        var headline = new Words { Text = review.Headline, Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 10) };
        var age = new Words { Text = last?.Status ?? "", Dock = DockStyle.Fill, ForeColor = Theme.Muted, Margin = new Padding(0, 0, 0, 6), Visible = last != null };
        FlowLayoutPanel looks = Bar();
        looks.Margin = new Padding(0, 0, 0, 10);
        looks.Visible = last != null;
        if (last != null)
        {
            box.MinimumSize = LogicalToDeviceUnits(new Size(400, 380));
            var some = Btn(LastReview.CheckChanged(last.Changed.Count), () => box.DialogResult = DialogResult.Yes, idleOnly: false);
            some.Visible = last.CanFollow;
            some.Enabled = last.Changed.Count > 0;
            looks.Controls.Add(some);
            looks.Controls.Add(Btn(LastReview.ScanAll, () => box.DialogResult = DialogResult.Retry, idleOnly: false));
        }
        var grown = Reading(review.WithOffers(Waiting), SpaceReview.Growing);
        var note = new Words { Text = review.Note, Dock = DockStyle.Fill, ForeColor = Theme.Muted, Margin = new Padding(0, 10, 0, 10), Visible = review.Note.Length > 0 };
        var details = Grid(Auto, Fill);
        details.Visible = false;
        var filter = new TextBox { Dock = DockStyle.Top, PlaceholderText = SpaceReview.Filter,
            AccessibleName = SpaceReview.Filter, Margin = new Padding(0, 0, 0, 10) };
        var detail = Reading(review.Full(), SpaceReview.More);
        filter.TextChanged += (_, _) => detail.Text = review.Full(filter.Text);
        details.Controls.Add(filter, 0, 0);
        details.Controls.Add(detail, 0, 1);
        var middle = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        middle.Controls.Add(grown);
        middle.Controls.Add(details);

        var buttons = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        foreach (var style in new[] { SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize })
            buttons.ColumnStyles.Add(new ColumnStyle(style, 100));
        Button more = null!;
        more = Btn(SpaceReview.More, () =>
        {
            details.Visible = !details.Visible;
            grown.Visible = !details.Visible;
            more.Text = details.Visible ? SpaceReview.Less : SpaceReview.More;
        }, idleOnly: false);
        more.Visible = review.Rows.Any(r => r.Comparable);
        // The question before anything is written comes after the fresh scan.
        var again = Btn(SpaceReview.Again, () => box.DialogResult = DialogResult.OK, idleOnly: false, primary: true);
        again.Visible = review.CanRecompress;
        var close = Btn(L.T("Kapat"), box.Close, idleOnly: false);
        box.CancelButton = close;
        buttons.Controls.Add(more, 0, 0);
        buttons.Controls.Add(again, 2, 0);
        buttons.Controls.Add(close, 3, 0);
        var layout = Grid(Auto, Auto, Auto, Fill, Auto, Auto);
        layout.Controls.Add(headline, 0, 0);
        layout.Controls.Add(age, 0, 1);
        layout.Controls.Add(looks, 0, 2);
        layout.Controls.Add(middle, 0, 3);
        layout.Controls.Add(note, 0, 4);
        layout.Controls.Add(buttons, 0, 5);
        box.Controls.Add(layout);
        box.Shown += (_, _) => { grown.Select(0, 0); close.Focus(); };
        Theme.Apply(box);
        return box;
    }

    /// <summary>What the notification was about, from what is known already. It starts no scan.</summary>
    async void ShowFound()
    {
        // A question that is open is answered first; the offer stays on its line meanwhile.
        if (IsDisposed || !idleReady || busy || !Tray.Enabled(Handle)) return;
        tabs.SelectedIndex = 2;
        if (!memory.CanProcess) return;
        var last = new LastReview(memory, Recompress.Candidates(memory));
        if (last.Ready) await ShowReview(last.Review(), last);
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
        var picked = new List<string>();
        using (Form box = ChooseDialog(SpaceReview.Again, choices, picked, all: true))
            if (box.ShowDialog(this) != DialogResult.OK) return;
        if (picked.Count > 0) await ReviewLoose(inspect: false, picked);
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
                Tell(L.T("Listede RomRedux'ün sıkıştırdığı bir hedef yok."));
                return;
            }
            // The comparison belongs to the history and stays there; a recompression goes on in the first tab.
            string? failure = null;
            string standing = historySummary.Text;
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
                stopReview.Visible = true;
                spaceReview.Visible = false;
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
                    Algorithm chosen = preview.Method;
                    loose = await Task.Run(() => Recompress.Prepare(memory, eng, token, chosen, only));
                    token.ThrowIfCancellationRequested();
                    if (loose.Count == 0)
                        Tell(L.F("{0} hedef kontrol edildi. Yeniden sıkıştırma adayı bulunamadı.", only?.Count ?? candidates.Count) + "\n\n" + Recompress.Hint);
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
                    stopReview.Visible = false;
                    spaceReview.Visible = true;
                }
                disks.Reload();
            }
            if (inspect && failure != null && !closeWhenDone) Tell(failure);
        }
        if (closeWhenDone) { Close(); return; }
        if (review != null)
        {
            await ShowReview(review, standingReview);
            return;
        }
        if (loose == null || loose.Count == 0) return;
        if (!Ask(L.F("{0} hedefte {1:N0} uygun dosya var. Toplam boyut {2}. Kazanç daha düşük olabilir.\n\n{3}\n\nYeniden sıkıştırılsın mı?",
                loose.Count, loose.Sum(r => (long)r.Files), Fmt.Bytes(Savings.Clamp(loose.Sum(r => (decimal)r.Bytes))),
                string.Join("\n", loose.OrderByDescending(r => r.Bytes).Take(8).Select(r => r.Path)))))
            return;
        await RunChecked("compress", loose.Select(r => r.Path).ToList(), null, loose);
    }

    async Task ShowReview(SpaceReview review, LastReview? last)
    {
        DialogResult answer;
        using (Form box = ReviewDialog(review, last)) answer = box.ShowDialog(this);
        UpdateWatchLine();
        if (answer == DialogResult.OK) await RecompressSome(review);
        else if (answer == DialogResult.Retry) await ReviewLoose(inspect: true, null);
        else if (answer == DialogResult.Yes) await ReviewLoose(inspect: true, last!.Changed);
    }

    bool settingRepeat;

    void SetRepeat(ComboBox box)
    {
        if (settingRepeat || box.SelectedIndex < 0) return;
        var wanted = (Schedule.Repeat)box.SelectedIndex;
        string? why = null;
        if (wanted == Schedule.Repeat.Off || SaveProfile())
        {
            why = Schedule.Set(wanted, elevated);
            if (why == null) return;
        }
        if (why != null) Tell(L.T("Otomatik tekrar ayarlanamadı:\n\n") + why);
        settingRepeat = true;
        box.SelectedIndex = (int)Schedule.Current();
        settingRepeat = false;
    }

    void ShowRow(TargetResult r, string action, bool cancelled)
    {
        if (Row(r.Path) is not { } row) return;
        preview.Remember(r, action, cancelled);
        long saved = r.Logical - r.DiskAfter;
        row.SubItems[1].Text = r.Unavailable ? "–" : Fmt.Bytes(r.Logical);
        row.SubItems[2].Text = r.Unavailable ? "–" : Fmt.Bytes(r.DiskAfter);
        row.SubItems[3].Text = saved > 0 ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, r.Logical)})" : "–";
        string done = action == "compress" ? L.T("sıkıştırıldı") : L.T("geri açıldı");
        SetStatus(row,
            r.Files == 0 ? L.T("dosya yok ya da erişilemedi")
            : action == "measure" && saved > 0 && r.LooseFiles > 0 ? L.F("{0:N0} aday dosya · {1}", r.LooseFiles, Fmt.Bytes(r.Loose))
            : action == "measure" ? (saved > 0 ? L.T("sıkıştırılmış") : L.T("sıkıştırılmamış"))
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
            ? L.F("Diskte: {0} → {1} · kazanç {2} ({3})", Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(before - after), Fmt.Percent(before - after, before))
            : L.F("Diskte: {0} → {1} · {2} geri doldu", Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(after - before)));
        if (estimate != null) text.AppendLine(estimate);
        text.AppendLine(L.F("Dosyalar: {0:N0} {1} · {2:N0} atlandı · {3:N0} başarısız", changed, (compress ? L.T("sıkıştırıldı") : L.T("geri açıldı")), skipped, failed));
        if (compress && SelectionPreview.HollowNote(results) is { } hollow) text.AppendLine(hollow);
        foreach (var (drive, free, now) in report.Free)
            text.AppendLine(L.F("Boş alan ({0}): {1} → {2}", drive.TrimEnd('\\'), Fmt.Bytes(free), Fmt.Bytes(now)));
        if (compress && skipped > 0)
            text.AppendLine(L.T("Atlananlar: küçük, zaten sıkıştırılmış ya da sıkışmayan türde (video, resim, arşiv) dosyalar."));
        if (failed > 0)
        {
            if (eng.AccessDenied > 0 && !elevated)
                text.AppendLine(L.F("{0:N0} dosyaya erişim reddedildi: yönetici olarak yeniden başlatıp tekrar dene.", eng.AccessDenied));
            if (!elevated && results.Any(r => r.Failures.Any(f => f.Reason == Engine.DriveReason)))
                text.AppendLine(L.T("Windows bu diskte dosya sıkıştırmayı henüz açmamış: RomRedux’u yönetici olarak yeniden başlatıp yeniden sıkıştır."));
            text.AppendLine(L.T("Başarısız dosyalardan örnekler:"));
            foreach (string error in eng.Errors.Take(8)) text.AppendLine("  " + error);
            text.AppendLine(L.T("Hepsi sebebiyle birlikte Hafıza sekmesinde, bu işlemin raporunda."));
        }
        return text.ToString().TrimEnd();
    }

    // ---------------------------------------------------------------- suggestions

    static readonly string[] AdminFolders = new[]
    {
        Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
    }.Select(Environment.GetFolderPath).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    async Task RunScanAsync()
    {
        if (busy) return;
        disks.Reload();
        string[] roots = disks.ToScan();
        if (roots.Length == 0) { Tell(DiskPanel.NothingChosen); return; }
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
            found = await Task.Run(() => eng.Suggest(token, roots));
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
        scanStatus.Text = found == null ? problem : L.F("Tarama bitti · {0:N0} dosyaya bakıldı.", eng.ScannedFiles) + " " + DiskPanel.ScanNote(roots, found);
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
    (string Text, Color Color, int Rank) Verdict(Suggestion s)
    {
        if (s.NeedsEstimate) return (SelectionPreview.Rescan, Theme.Muted, 2);
        if (s.EstimatedGain <= 0) return (L.T("Bu yöntemle kazanç beklenmiyor."), Theme.Muted, 2);
        long changed = s.Logical > 0 ? 100 * s.RecentBytes / s.Logical : 0;
        string text = changed < 20 ? L.T("Uygun")
            : changed < 50 ? L.F("Kısmen: 14 günde %{0}'i değişti, o kısım geri açılır", changed)
            : L.F("Önerilmez: 14 günde %{0}'i değişti, kazanç kalmaz", changed);
        Color color = changed < 20 ? Color.Empty
            : changed < 50 ? Theme.Muted
            : Theme.Bad;
        if (changed < 50 && !elevated && AdminFolders.Any(f => s.Path.StartsWith(f + '\\', StringComparison.OrdinalIgnoreCase)))
            text += L.T(", yönetici olarak açınca");
        if (changed < 20 && s.OnDisk < s.Logical - s.Logical / 50) text += L.T(", bir kısmı zaten sıkıştırılmış");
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

    void FillSuggestions()
    {
        foreach (var suggestion in memory.Suggestions) suggestion.SelectMethod(preview.Method);
        var marked = new HashSet<string>(
            suggestions.CheckedItems.Cast<ListViewItem>().Select(i => ((Suggestion)i.Tag!).Path), StringComparer.OrdinalIgnoreCase);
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

        suggestions.BeginUpdate();
        suggestions.Items.Clear();
        long total = 0;
        foreach (var (s, verdict) in rows)
        {
            if (verdict.Rank < 2) total += s.EstimatedGain;
            var item = new ListViewItem(new[]
            {
                s.Path,
                Fmt.Bytes(s.Logical),
                Fmt.Bytes(s.Compressible),
                s.NeedsEstimate ? "–" : $"≈ {Fmt.Bytes(s.EstimatedGain)} ({Fmt.Percent(s.EstimatedGain, s.Logical)})",
                verdict.Text,
            })
            { Tag = s, UseItemStyleForSubItems = false, ToolTipText = $"{s.Path}\n{verdict.Text}", Checked = marked.Contains(s.Path) };
            item.SubItems[4].ForeColor = verdict.Color;
            suggestions.Items.Add(item);
        }
        for (int i = 0; i < SuggestTitles.Length; i++)
            suggestions.Columns[i].Text = SuggestTitles[i] + (i != suggestSort ? "" : suggestDescending ? " ▼" : " ▲");
        suggestions.EndUpdate();
        ShowPicked();
        string when = (memory.ScanDate is { } scanned ? Fmt.When(scanned) : "");
        scanSummary.Text =
            memory.ScanDate == null ? L.T("Henüz tarama yapılmadı.")
            : rows.Any(r => r.Folder.NeedsEstimate) ? SelectionPreview.Rescan
            : suggestions.Items.Count == 0 ? L.F("Son tarama: {0} · sıkıştırmaya değer klasör bulunamadı", when)
            : L.F("Son tarama: {0} · {1} aday · önerilmeyenler dışında tahmini kazanç ≈ {2}", when, suggestions.Items.Count, Fmt.Bytes(total));
    }

    /// <summary>Says under the list what the ticked rows add up to.</summary>
    void ShowPicked()
    {
        List<Suggestion> picked = suggestions.CheckedItems.Cast<ListViewItem>().Select(i => (Suggestion)i.Tag!).ToList();
        pickSummary.Text = picked.Count == 0 ? L.T("İşaretli klasör yok.")
            : picked.Any(s => s.NeedsEstimate) ? SelectionPreview.Rescan
            : L.F("İşaretli: {0} klasör · {1} · tahmini kazanç ≈ {2}", picked.Count, Fmt.Bytes(picked.Sum(s => s.Logical)), Fmt.Bytes(picked.Sum(s => s.EstimatedGain)));
    }

    /// <summary>Ticks every "Uygun" row.</summary>
    void CheckAdvised()
    {
        int found = 0;
        foreach (ListViewItem item in suggestions.Items)
        {
            var s = (Suggestion)item.Tag!;
            if (Verdict(s).Rank != 0) continue;
            item.Checked = true;
            found++;
        }
        if (found == 0) Tell(L.T("İşaretlenecek uygun öneri yok."));
    }

    void UncheckSuggestions()
    {
        foreach (ListViewItem item in suggestions.Items) item.Checked = false;
    }

    void AddSuggested()
    {
        List<Suggestion> picked = suggestions.CheckedItems.Cast<ListViewItem>().Select(i => (Suggestion)i.Tag!).ToList();
        if (picked.Count == 0)
        {
            Tell(L.T("Önce önerilerden en az birini işaretle."));
            return;
        }
        // The scan has measured these folders already: its numbers go into the new rows, nothing is measured twice.
        AddTargets(picked.Select(s => s.Path), measure: false);
        foreach (Suggestion s in picked)
        {
            if (Row(s.Path) is not { } row || row.SubItems[4].Text != Unmeasured) continue;
            preview.Remember(s);
            long saved = s.Logical - s.OnDisk;
            row.SubItems[1].Text = Fmt.Bytes(s.Logical);
            row.SubItems[2].Text = Fmt.Bytes(s.OnDisk);
            row.SubItems[3].Text = saved > 0 ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, s.Logical)})" : "–";
            SetStatus(row, SelectionPreview.ScanStatus(s.NeedsEstimate ? null : s.EstimatedGain));
        }
        UncheckSuggestions();
        FillSuggestions();
        RefreshSelection();
        tabs.SelectedIndex = 0;
    }

    /// <summary>Moves the ticked suggestions to Korunanlar: no run enters them and no scan offers them again.</summary>
    void ProtectSuggested()
    {
        List<string> paths = suggestions.CheckedItems.Cast<ListViewItem>().Select(i => ((Suggestion)i.Tag!).Path).ToList();
        if (paths.Count == 0)
        {
            Tell(L.T("Önce önerilerden en az birini işaretle."));
            return;
        }
        foreach (string path in paths)
        {
            if (!memory.Excluded.Contains(path, StringComparer.OrdinalIgnoreCase)) memory.Excluded.Add(path);
            // A protected folder has no place in the compress list either.
            Row(path)?.Remove();
        }
        memory.Suggestions.RemoveAll(s => paths.Contains(s.Path, StringComparer.OrdinalIgnoreCase));
        InvalidateReadings(memory.Targets);
        bool saved = SaveTargets();
        FillProtected();
        FillSuggestions();
        scanStatus.Text = saved ? L.F("{0} klasör Korunanlar'a alındı.", paths.Count) : memory.Warning;
    }

    // ---------------------------------------------------------------- memory

    // Stands in for a node's children until the node is opened: a report is read only when someone looks at it.
    static readonly object Pending = new();
    static Color FailedColor => Theme.Bad;

    /// <summary>One line per run, newest first; a run opens into its report. Runs that were open stay open.</summary>
    void FillHistory()
    {
        idle.Reset();
        UpdateIdleStrip();
        var open = history.Nodes.Cast<TreeNode>().Where(n => n.IsExpanded).SelectMany(n => (List<HistoryEntry>)n.Tag!).ToHashSet();
        List<List<HistoryEntry>> runs = memory.Runs();
        history.BeginUpdate();
        history.Nodes.Clear();
        foreach (List<HistoryEntry> run in Enumerable.Reverse(runs))
        {
            var node = new TreeNode(RunTitle(run)) { Tag = run };
            node.Nodes.Add(new TreeNode { Tag = Pending });
            history.Nodes.Add(node);
            if (run.Any(open.Contains)) node.Expand();
        }
        history.EndUpdate();

        UpdateChart();
        HistoryEntry? last = memory.History.LastOrDefault(h => h.Action == "compress");
        historySummary.Text = runs.Count == 0
            ? L.T("Bu bilgisayarda henüz işlem yapılmadı.")
            : L.F("{0} işlem · ", runs.Count) +
              (last == null ? L.T("henüz sıkıştırma yok") : L.F("son sıkıştırma: {0}", Date(last.When)));
        foreach (ListViewItem row in targets.Items) row.SubItems[5].Text = LastCompressed((string)row.Tag!);
        UpdateWatchLine();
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
        text.Append(compress ? L.F("kazanç {0}", Fmt.Bytes(before - after)) : L.F("{0} geri doldu", Fmt.Bytes(after - before)));
        text.Append(L.F(" · süre {0}", Fmt.Duration(TimeSpan.FromSeconds(run.Sum(h => h.Seconds)))));
        if (failed > 0) text.Append(L.F(" · {0:N0} başarısız", failed));
        return text.ToString();
    }

    static string EntryLine(HistoryEntry h)
    {
        bool compress = h.Action == "compress";
        var text = new StringBuilder($"{h.Path} · {Fmt.Bytes(h.Before)} → {Fmt.Bytes(h.After)} · ");
        text.Append(compress ? L.F("kazanç {0}", Fmt.Bytes(h.Before - h.After)) : L.F("{0} geri doldu", Fmt.Bytes(h.After - h.Before)));
        if (compress && !h.Cancelled && h.Estimated is long estimate) text.Append(L.F(" · tahmin ≈ {0}", Fmt.Bytes(estimate)));
        text.Append(L.F(" · {0:N0} {1} · {2:N0} atlandı", h.Changed, (compress ? L.T("sıkıştırıldı") : L.T("geri açıldı")), h.Skipped));
        if (h.Failed > 0) text.Append(L.F(" · {0:N0} başarısız", h.Failed));
        return text.ToString();
    }

    void OpenNode(TreeNode node)
    {
        if (node.Nodes.Count != 1 || node.Nodes[0].Tag != Pending) return;
        history.BeginUpdate();
        node.Nodes.Clear();
        if (node.Tag is List<HistoryEntry> run)
        {
            FillRun(node, run);
        }
        else if (node.Tag is ValueTuple<string, List<Failure>> group)
        {
            // The files of one target: its own path is left off, the reason too when the head already names the only one.
            string prefix = group.Item1 + "\\";
            bool oneReason = group.Item2.Select(f => f.Reason).Distinct().Count() == 1;
            node.Nodes.AddRange(group.Item2.Select(f => new TreeNode(
                (f.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? f.Path[prefix.Length..] : f.Path) +
                (oneReason ? "" : " · " + L.Reason(f.Reason)))).ToArray());
        }
        history.EndUpdate();
    }

    /// <summary>The report of one run: totals, free space, the files it could not do and its targets one by one.</summary>
    void FillRun(TreeNode node, List<HistoryEntry> run)
    {
        bool compress = run[0].Action == "compress";
        long before = run.Sum(h => h.Before), after = run.Sum(h => h.After);
        int changed = run.Sum(h => h.Changed), skipped = run.Sum(h => h.Skipped), failed = run.Sum(h => h.Failed);
        RunReport? report = memory.LoadReport(run[0].Run);

        node.Nodes.Add(compress
            ? L.F("Diskte: {0} → {1} · kazanç {2} ({3})", Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(before - after), Fmt.Percent(before - after, before))
            : L.F("Diskte: {0} → {1} · {2} geri doldu", Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(after - before)));
        if (SelectionPreview.EstimateNote(run) is { } estimate) node.Nodes.Add(estimate);
        node.Nodes.Add(L.F("Dosyalar: {0:N0} {1} · {2:N0} atlandı · {3:N0} başarısız", changed, (compress ? L.T("sıkıştırıldı") : L.T("geri açıldı")), skipped, failed));
        if (report != null)
        {
            foreach (var (drive, free, now) in report.Free)
                node.Nodes.Add(L.F("Boş alan ({0}): {1} → {2}", drive.TrimEnd('\\'), Fmt.Bytes(free), Fmt.Bytes(now)));
            node.Nodes.Add(report.Elevated ? L.T("Yönetici olarak çalıştı.") : L.T("Yönetici olmadan çalıştı."));
        }
        if (failed > 0) node.Nodes.Add(FailureNode(run, report, failed));
        TreeNode list = node.Nodes.Add(L.F("Hedefler: {0:N0}", run.Count));
        foreach (HistoryEntry h in run)
            list.Nodes.Add(new TreeNode(EntryLine(h)) { Tag = h, ForeColor = h.Failed > 0 ? FailedColor : Color.Empty });
    }

    TreeNode FailureNode(List<HistoryEntry> run, RunReport? report, int failed)
    {
        var node = new TreeNode(L.F("Başarısız dosyalar: {0:N0}", failed)) { ForeColor = FailedColor };
        if (report == null)
        {
            // Without a report the history lines still say which target lost how many files; only the names are gone.
            node.Nodes.Add(run[0].Run.Length == 0
                ? L.T("Bu kayıt raporlardan önce yazıldı: dosyaların adı ve sebebi tutulmadı, yalnızca hangi hedefte kaç tane olduğu.")
                : L.T("Bu işlemin rapor dosyası bulunamadı: dosyaların adı ve sebebi yok, yalnızca hangi hedefte kaç tane olduğu."));
            foreach (HistoryEntry h in run.Where(h => h.Failed > 0).OrderByDescending(h => h.Failed))
                node.Nodes.Add(new TreeNode(L.F("{0} · {1:N0} dosya", h.Path, h.Failed)) { Tag = h });
            return node;
        }
        // A target whose line was deleted from the run is no longer part of its report.
        var groups = report.Failed.Where(g => run.Any(h => string.Equals(h.Path, g.Target, StringComparison.OrdinalIgnoreCase))).ToList();
        if (!report.Elevated && groups.Any(g => g.Files.Any(f => f.Reason == Engine.DeniedReason)))
            node.Nodes.Add(L.T("Erişimi reddedilenler için: yönetici olarak yeniden başlat ve aynı klasörleri yeniden sıkıştır."));
        if (!report.Elevated && groups.Any(g => g.Files.Any(f => f.Reason == Engine.DriveReason)))
            node.Nodes.Add(L.T("Windows bu diskte dosya sıkıştırmayı henüz açmamış: RomRedux’u yönetici olarak yeniden başlatıp yeniden sıkıştır."));
        foreach (var group in groups)
        {
            string reasons = string.Join(", ", group.Files.GroupBy(f => f.Reason).OrderByDescending(r => r.Count()).Select(r => $"{r.Count():N0} {L.Reason(r.Key)}"));
            var folder = new TreeNode($"{group.Target} · {reasons}") { Tag = group };
            folder.Nodes.Add(new TreeNode { Tag = Pending });
            node.Nodes.Add(folder);
        }
        return node;
    }

    /// <summary>The history lines the selection stands for: one target's, or the whole run's from any other line of it.</summary>
    List<HistoryEntry> PickedEntries()
    {
        for (TreeNode? node = history.SelectedNode; node != null; node = node.Parent)
        {
            if (node.Tag is HistoryEntry one) return [one];
            if (node.Tag is List<HistoryEntry> run) return run;
        }
        return [];
    }

    void UndoFromHistory()
    {
        List<HistoryEntry> picked = PickedEntries();
        if (picked.Count == 0) return;
        List<string> paths = picked.Select(h => h.Path).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => Directory.Exists(p) || File.Exists(p)).ToList();
        if (paths.Count == 0)
        {
            Tell(L.T("Bu yol artık yok."));
            return;
        }
        foreach (string path in paths.Where(p => Row(p) == null)) targets.Items.Add(NewRow(path));
        SaveTargets();
        tabs.SelectedIndex = 0;
        Decompress(paths);
    }

    void DeleteHistoryEntry()
    {
        List<HistoryEntry> picked = PickedEntries();
        if (picked.Count == 0) return;
        if (picked.Count > 1 && !Ask(L.F("Bu işlemin {0:N0} hedefinin kaydı ve raporu silinsin mi? Dosyalara dokunulmaz.", picked.Count))) return;
        int left = memory.Forget(picked);
        SavedReview.Prune(memory);
        ShowProtectionState();
        if (left > 0) Tell(L.F("{0:N0} rapor dosyası silinemedi; kayıtlar silindi.", left));
        FillHistory();
    }

    void ClearHistory()
    {
        if (busy)
        {
            Tell(L.T("Önce süren işlemin bitmesini bekle."));
            return;
        }
        if (memory.History.Count == 0)
        {
            Tell(L.T("Geçmiş zaten boş."));
            return;
        }
        if (!Ask(L.T("Bütün geçmiş ve raporlar silinsin mi? Liste, Korunanlar ve dosyalar olduğu gibi kalır; sıkışık dosyalar sıkışık kalır."))) return;
        int left = memory.ClearHistory();
        SavedReview.Prune(memory);
        ShowProtectionState();
        if (left > 0) Tell(L.F("{0:N0} rapor dosyası silinemedi; kayıtlar silindi.", left));
        FillHistory();
    }

    void FillProtected()
    {
        excluded.Items.Clear();
        void Add(string path, string text) =>
            excluded.Items.Add(new ListViewItem([text, FolderSizes.Text(path)]) { Tag = path, ToolTipText = path });
        foreach (string path in Engine.BuiltInProtected) Add(path, path + L.T("   (sabit)"));
        foreach (string path in memory.Excluded) Add(path, path);
        ReadProtectedSizes();
    }

    /// <summary>Fills in the sizes while the Protected page is in view; the user's own folders come first.</summary>
    void ReadProtectedSizes()
    {
        if (tabs.SelectedIndex == 3) ReadSizes(FolderSizes.Pending(Shielded));
    }

    void ReadSizes(string[] wanted)
    {
        // Without a handle an answer could not come back to this thread; HandleCreated asks again.
        if (!IsHandleCreated || sizing.IsCancellationRequested) return;
        // A folder added while a large one is being read does not wait for it.
        string[] paths = wanted.Where(sizesAsked.Add).ToArray();
        if (paths.Length == 0) return;
        FolderSizes.Read(paths, path => Post(w => w.ShowSizeText(path)), path => Post(w => w.ShowProtectedSize(path)), sizing.Token);
    }

    /// <summary>From a background thread to the window, or to the one that took its place meanwhile.</summary>
    void Post(Action<MainForm> action)
    {
        for (MainForm? window = this; window != null; window = window.heir)
            if (window.heir == null)
                try { window.BeginInvoke(() => action(window)); return; }
                catch (InvalidOperationException) { } // it has just closed, or handed over
    }

    void ShowSizeText(string path)
    {
        string text = FolderSizes.Text(path);
        foreach (ListViewItem row in excluded.Items)
            if ((string)row.Tag! == path && row.SubItems[1].Text != text) row.SubItems[1].Text = text;
    }

    void ShowProtectedSize(string path)
    {
        sizesAsked.Remove(path);
        ShowSizeText(path);
        ShowDiskShare(CheckedPaths());
    }

    void AddProtected()
    {
        using var dialog = new FolderBrowserDialog { Description = L.T("Hiç dokunulmayacak klasörü seç"), UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = Engine.Normalize(dialog.SelectedPath);
        if (memory.Excluded.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        memory.Excluded.Add(path);
        InvalidateReadings(memory.Targets);
        SaveProfile();
        FillProtected();
        FillSuggestions();
    }

    void RemoveProtected()
    {
        int index = (excluded.SelectedIndices.Count == 0 ? -1 : excluded.SelectedIndices[0]) - Engine.BuiltInProtected.Length;
        if (index < 0 || index >= memory.Excluded.Count) return;
        string path = memory.Excluded[index];
        InvalidateReadings(memory.Targets);
        memory.Excluded.RemoveAt(index);
        if (!SaveProfile() && !memory.NeedsReview) memory.Excluded.Insert(index, path);
        FillProtected();
        FillSuggestions();
    }
}
