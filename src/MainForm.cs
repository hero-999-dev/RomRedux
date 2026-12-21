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

    readonly Memory memory;
    readonly bool elevated;
    readonly DiskPanel disks = new() { Dock = DockStyle.Top };
    readonly TabControl tabs = new ThemedTabs { Dock = DockStyle.Fill };
    readonly ListView targets = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, AllowDrop = true, ShowItemToolTips = true };
    readonly TreeView history = new() { Dock = DockStyle.Fill, HideSelection = false };
    readonly ListView suggestions = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, ShowItemToolTips = true };
    readonly ListBox excluded = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    readonly ComboBox algorithm = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250, Margin = new Padding(0, 3, 10, 0) };
    readonly ProgressBar progress = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right, Height = 10, Maximum = 1000 };
    readonly Label progressText = Line();
    readonly Label currentFile = Line();
    readonly Label historySummary = Line();
    readonly Label scanSummary = Line();
    readonly Label scanStatus = Line();
    readonly Label pickSummary = Line();
    readonly SelectionPreview preview = new();
    readonly CheckBox autoMeasure = new();
    readonly Label readingNote = Line();
    Control readingOptions = null!;
    Activity activity = new();
    string recentCheck = "";
    readonly Label selectedCount = new(), totalSize = new(), estimatedGain = new();
    readonly Control adminStrip;
    Control welcome = null!, toolbar = null!, selectionBar = null!;
    Button measure = null!, compress = null!, decompress = null!, remove = null!;
    readonly TextBox result = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
    readonly System.Windows.Forms.Timer tick = new() { Interval = 200 };
    readonly List<Button> idleButtons = [];
    readonly Button stop, stopScan, pause;

    Engine? engine;
    CancellationTokenSource? cts;
    bool busy, scanning, measuring, closeWhenDone, changingList;

    // The suggestions' columns; a click on a head sorts by it, largest estimated gain first until then.
    static string[] SuggestTitles => [L.T("Klasör"), L.T("Boyut"), L.T("Sıkışabilir"), L.T("Tahmini kazanç"), L.T("Öneri")];
    int suggestSort = 3;
    bool suggestDescending = true;
    int ticks;

    public MainForm() : this(null) { }

    public MainForm(string? memoryFile)
    {
        memory = Memory.Load(memoryFile);
        L.Use(memory.Language);
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);

        SuspendLayout();
        Text = elevated ? Title + L.T(" (yönetici)") : Title;
        Font = new Font("Segoe UI", 9f);
        BackColor = Theme.Canvas;
        ForeColor = Theme.Ink;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1040, 700);
        MinimumSize = new Size(860, 580);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = LoadIcon();

        stop = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        stopScan = Btn(L.T("Durdur"), StopRun, idleOnly: false);
        pause = Btn(L.T("Duraklat"), TogglePause, idleOnly: false);
        stop.Enabled = stopScan.Enabled = pause.Enabled = false;
        scanStatus.ForeColor = currentFile.ForeColor = Theme.Muted;

        var diskRow = new RowStyle(SizeType.Absolute);
        var root = Grid(diskRow, Auto, Auto, Auto, Auto, Fill, Auto);
        root.Padding = new Padding(10);
        root.Controls.Add(BuildDiskStrip(diskRow), 0, 0);
        adminStrip = BuildAdminStrip();
        root.Controls.Add(adminStrip, 0, 1);
        root.Controls.Add(BuildProtectionStrip(), 0, 2);
        root.Controls.Add(BuildUpdateStrip(), 0, 3);
        root.Controls.Add(BuildIdleStrip(), 0, 4);
        tabs.TabPages.Add(Page(L.T("Sıkıştır"), BuildCompressPage()));
        tabs.TabPages.Add(Page(L.T("Öneriler"), BuildSuggestPage()));
        tabs.TabPages.Add(Page(L.T("Hafıza"), BuildHistoryPage()));
        tabs.TabPages.Add(Page(L.T("Korunanlar"), BuildProtectedPage()));
        root.Controls.Add(tabs, 0, 5);
        root.Controls.Add(BuildVersionBar(), 0, 6);
        Controls.Add(root);

        changingList = true;
        foreach (string path in memory.Targets) targets.Items.Add(NewRow(path));
        changingList = false;
        tabs.SelectedIndexChanged += (_, _) => RefreshAdmin();
        FillSuggestions();
        FillHistory();
        FillProtected();
        RestoreMeasurements();
        ShowProtectionState();
        if (memory.NeedsReview) tabs.SelectedIndex = 3;
        progressText.Text = L.T("Hazır");
        if (Updater.JustUpdated)
            result.Text = L.F("RomRedux {0} sürümü açıldı.", Updater.CurrentText);
        RefreshSelection();
        if (memoryFile == null) Shown += (_, _) =>
        {
            if (!Updater.WindowReady()) { Close(); return; }
            idleReady = true;
            if (Updater.CheckOnStartup) _ = CheckUpdate(manual: false);
            _ = MeasureAtStartup();
        };
        tick.Tick += OnTick;
        FormClosed += (_, _) => { idleReady = false; idle.Reset(); tick.Dispose(); };
        ResumeLayout(true);
    }

    // ---------------------------------------------------------------- layout

    static RowStyle Auto => new(SizeType.AutoSize);
    static RowStyle Fill => new(SizeType.Percent, 100);

    static TableLayoutPanel Grid(params RowStyle[] rows)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (RowStyle row in rows) grid.RowStyles.Add(row);
        return grid;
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

    static FlowLayoutPanel Bar() => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 0, 2),
    };

    Button Btn(string text, Action click, bool idleOnly = true, bool primary = false)
    {
        var button = new ThemedButton
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6, 2, 6, 2),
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

    Control BuildAdminStrip()
    {
        FlowLayoutPanel strip = Bar();
        strip.Margin = new Padding(3, 0, 3, 4);
        strip.Visible = !elevated;
        strip.Controls.Add(new Label
        {
            Text = L.T("Yönetici değil: Program Files gibi korumalı klasörlerde bazı dosyalar atlanabilir."),
            AutoSize = true,
            MaximumSize = new Size(520, 0),   // long languages wrap here, so the button keeps its place
            Margin = new Padding(0, 8, 10, 0),
            ForeColor = Theme.Warn,
        });
        strip.Controls.Add(Btn(L.T("Yönetici olarak yeniden başlat"), RestartAsAdmin));
        return strip;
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
        autoMeasure.Enabled = memory.CanProcess && !busy;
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
    bool updating;

    Control BuildUpdateStrip()
    {
        updateStrip.Margin = new Padding(3, 0, 3, 4);
        updateStrip.Visible = false;
        updateText.Font = new Font(Font, FontStyle.Bold);
        updateStrip.Controls.Add(updateText);
        updateStrip.Controls.Add(Btn(L.T("Güncelle"), () => _ = InstallUpdate()));
        updateStrip.Controls.Add(Btn(L.T("Sürüm notları"), () => { if (offered != null) Updater.Open(offered.Page); }, idleOnly: false));
        updateStrip.Controls.Add(Btn(L.T("Sonra"), () => updateStrip.Visible = false, idleOnly: false));
        return updateStrip;
    }

    Control BuildVersionBar()
    {
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 2, Margin = new Padding(3, 4, 3, 0),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        FlowLayoutPanel updates = Bar(), bar = Bar();
        updates.WrapContents = bar.WrapContents = false;
        var releases = new LinkLabel
        {
            Text = L.F("RomRedux {0}", Updater.CurrentText),
            AutoSize = true,
            Margin = new Padding(0, 8, 10, 0),
            LinkColor = Theme.Link, VisitedLinkColor = Theme.Link, ActiveLinkColor = Theme.Gain,
            AccessibleDescription = Updater.ReleasesPage,
        };
        releases.LinkClicked += (_, _) => Updater.Open(Updater.ReleasesPage);
        var hint = new ToolTip();
        hint.SetToolTip(releases, Updater.ReleasesPage);
        releases.Disposed += (_, _) => hint.Dispose();
        updates.Controls.Add(releases);
        updates.Controls.Add(Btn(L.T("Güncellemeye bak"), () => _ = CheckUpdate(manual: true), idleOnly: false));
        var licences = new LinkLabel
        {
            Text = L.T("Lisanslar"), AutoSize = true, Margin = new Padding(10, 8, 0, 0),
            LinkColor = Theme.Link, VisitedLinkColor = Theme.Link, ActiveLinkColor = Theme.Gain,
        };
        licences.LinkClicked += (_, _) => ShowNotices();
        updates.Controls.Add(licences);
        bar.Controls.Add(new Label { Text = L.T("Dil:"), AutoSize = true, Margin = new Padding(16, 8, 4, 0) });
        var language = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, Margin = new Padding(0, 4, 0, 0) };
        foreach (var (_, name) in L.Languages) language.Items.Add(name);
        language.SelectedIndex = Array.FindIndex(L.Languages, l => l.Code == L.Code);
        language.SelectedIndexChanged += (_, _) => ChangeLanguage(language);
        bar.Controls.Add(language);
        bar.Controls.Add(new Label { Text = L.T("Tema:"), AutoSize = true, Margin = new Padding(12, 8, 4, 0) });
        var theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 4, 0, 0) };
        foreach (var (_, name) in Theme.Choices) theme.Items.Add(L.T(name));
        theme.Width = OptionWidth(theme, 16);
        theme.SelectedIndex = Math.Max(0, Array.FindIndex(Theme.Choices, c => c.Code == memory.Theme));
        theme.SelectedIndexChanged += (_, _) => ChangeTheme(theme);
        bar.Controls.Add(theme);
        footer.Controls.Add(updates, 0, 0);
        footer.Controls.Add(bar, 1, 0);
        footer.Controls.Add(checkNote, 0, 1);
        footer.SetColumnSpan(checkNote, 2);
        checkNote.TextChanged += (_, _) => checkNote.Visible = checkNote.Text.Length > 0;
        return footer;
    }

    readonly Label checkNote = new()
    {
        AutoSize = true, Visible = false, Margin = Padding.Empty, ForeColor = Theme.Muted,
    };

    // TextRenderer returns physical pixels. The form will scale these design widths once more on load.
    int OptionWidth(ComboBox box, int padding)
    {
        int text = box.Items.Cast<string>().Max(s => TextRenderer.MeasureText(s, Font).Width);
        return (int)Math.Ceiling((text + SystemInformation.VerticalScrollBarWidth) * 96.0 / DeviceDpi) + padding;
    }

    /// <summary>Like the language: kept at once, shown from the next start, which the window offers now.</summary>
    void ChangeTheme(ComboBox box)
    {
        string code = Theme.Choices[box.SelectedIndex].Code;
        if (code == memory.Theme) return;
        memory.Theme = code;
        if (!SaveProfile()) return;
        OfferRestart(L.T("Yeni tema bir sonraki açılışta gelir."), L.T("Yeni tema RomRedux yeniden açılınca gelir. Şimdi yeniden açılsın mı?"));
    }

    void OfferRestart(string later, string question)
    {
        if (busy)
        {
            Tell(later);
            return;
        }
        if (!Ask(question)) return;
        try
        {
            Updater.Restart(updated: false);
            Close();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Tell(later);
        }
    }

    /// <summary>The new language is kept at once and shown from the next start; the window offers that start now.</summary>
    void ChangeLanguage(ComboBox box)
    {
        string code = L.Languages[box.SelectedIndex].Code;
        if (code == L.Code && memory.Language is { Length: > 0 }) return;
        memory.Language = code;
        if (!SaveProfile()) return;
        if (code == L.Code) return;
        if (busy)
        {
            Tell(L.T("Yeni dil bir sonraki açılışta gelir."));
            return;
        }
        if (!Ask(L.T("Yeni dil RomRedux yeniden açılınca gelir. Şimdi yeniden açılsın mı?"))) return;
        try
        {
            Updater.Restart(updated: false);
            Close();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Tell(L.T("Yeni dil bir sonraki açılışta gelir."));
        }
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
        }
        catch (UpdateLimitException e)
        {
            checkNote.Text = CheckFailed(e);
            if (manual) Tell(checkNote.Text);
            return;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            checkNote.Text = CheckFailed(e);
            if (manual) Tell(L.T("GitHub'a ulaşılamadı; internet bağlantısını sonra yeniden dene.\n\n") + e.Message);
            return;
        }
        checkNote.Text = "";
        if (latest == null || !Updater.IsNewer(latest))
        {
            updateStrip.Visible = false;
            if (manual) Tell(L.F("GitHub'da RomRedux {0} sürümünden daha yeni bir sürüm yok.", Updater.CurrentText));
            return;
        }
        offered = latest;
        updateText.Text = L.F("Yeni sürüm var: RomRedux {0} (bu kopya {1}).", latest.Version.ToString(3), Updater.CurrentText);
        updateStrip.Visible = true;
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
        Close();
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
        center.Controls.Add(new Label
        {
            Text = L.T("Ne kadar yer açabilirsin?"), Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            Anchor = AnchorStyles.None, AutoSize = true, Margin = new Padding(0, 0, 0, 8),
        }, 0, 2);
        center.Controls.Add(new Label
        {
            Text = L.T("Klasör veya dosyaları buraya sürükle ya da aşağıdan seç."),
            Anchor = AnchorStyles.None, AutoSize = true, ForeColor = Theme.Muted,
        }, 0, 3);
        var add = Bar();
        add.Dock = DockStyle.None;
        add.Anchor = AnchorStyles.None;
        add.Margin = new Padding(0, 16, 0, 10);
        add.Controls.Add(Btn(L.T("Klasör ekle"), AddFolder, primary: true));
        add.Controls.Add(Btn(L.T("Dosya ekle"), AddFile));
        foreach (Control button in add.Controls) button.Anchor = AnchorStyles.None;
        center.Controls.Add(add, 0, 4);
        center.Controls.Add(new Label
        {
            Text = L.T("RomRedux önce tahmini kazancı gösterir. Sıkıştırmayı sen başlatırsın."),
            Anchor = AnchorStyles.None, AutoSize = true, ForeColor = Theme.Muted,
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
        autoMeasure.Text = L.T("Açılışta ölç");
        autoMeasure.Checked = memory.MeasureOnStartup;
        autoMeasure.AutoSize = true;
        autoMeasure.Margin = new Padding(6, 3, 5, 3);
        var tip = new ToolTip();
        tip.SetToolTip(autoMeasure, SelectionPreview.AutoHint);
        autoMeasure.Disposed += (_, _) => tip.Dispose();
        autoMeasure.AccessibleDescription = SelectionPreview.AutoHint;
        readingNote.ForeColor = Theme.Muted;
        autoMeasure.CheckedChanged += (_, _) =>
        {
            bool enabled = autoMeasure.Checked == true;
            if (enabled == memory.MeasureOnStartup) return;
            if (busy || !memory.CanProcess) { autoMeasure.Checked = memory.MeasureOnStartup; return; }
            memory.MeasureOnStartup = enabled;
            if (!SaveProfile())
            {
                memory.MeasureOnStartup = !enabled;
                autoMeasure.Checked = !enabled;
            }
        };
        return Pair(readingNote, autoMeasure);
    }

    Task MeasureAtStartup() => memory.MeasureOnStartup && memory.CanProcess
        ? RunAsync("measure", SelectionPreview.Restored(memory.Targets)) : Task.CompletedTask;

    void RestoreMeasurements()
    {
        foreach (var (path, entry) in memory.LastReadings())
        {
            if (Row(path) is not { } row) continue;
            preview.Restore(path, entry);
            long saved = entry.Size - entry.Disk;
            row.SubItems[1].Text = Fmt.Bytes(entry.Size);
            row.SubItems[2].Text = Fmt.Bytes(entry.Disk);
            row.SubItems[3].Text = saved > 0 ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, entry.Size)})" : "–";
            SetStatus(row, SelectionPreview.Status(entry));
        }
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
            pair.Margin = new Padding(0, 0, 24, 0);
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
            value.Font = new Font(Font.FontFamily, 11, FontStyle.Bold);
            value.AutoSize = true;
            value.Margin = new Padding(0, 2, 0, 0);
            pair.Controls.Add(value, 0, 1);
            metrics.Controls.Add(pair);
        }
        Value(L.T("İşaretli"), selectedCount, SelectionPreview.CheckHint);
        Value(L.T("Toplam boyut"), totalSize);
        Value(L.T("Tahmini kazanç"), estimatedGain, SelectionPreview.GainHint);
        estimatedGain.ForeColor = Theme.Gain;
        measure = Btn(L.T("Ölç"), () => Start("measure"));
        decompress = Btn(L.T("Geri aç"), () => Decompress(CheckedPaths()));
        compress = Btn(L.T("Sıkıştır"), () => Start("compress"), primary: true);
        var actions = Bar();
        actions.WrapContents = false;
        actions.Margin = new Padding(0, 3, 0, 0);
        actions.Controls.AddRange([measure, decompress, compress, pause, stop]);
        foreach (Control button in actions.Controls) button.Anchor = AnchorStyles.None;
        var strip = Pair(metrics, actions);
        strip.BackColor = Theme.Soft;
        strip.Padding = new Padding(12, 8, 6, 6);
        return strip;
    }

    Control BuildCompressPage()
    {
        var outputRow = new RowStyle(SizeType.Absolute, 0);
        TableLayoutPanel page = Grid(Auto, Fill, Auto, Auto, Auto, Auto, Auto, outputRow);

        var list = Bar();
        list.WrapContents = false;
        list.Controls.Add(Btn(L.T("Klasör ekle"), AddFolder));
        list.Controls.Add(Btn(L.T("Dosya ekle"), AddFile));
        list.Controls.Add(remove = Btn(L.T("Listeden kaldır"), RemoveSelected));
        var method = Bar();
        method.WrapContents = false;
        method.Controls.Add(new Label { Text = L.T("Yöntem:"), AutoSize = true, Margin = new Padding(0, 8, 4, 0) });
        foreach (var (_, label) in Algorithms) algorithm.Items.Add(label);
        algorithm.Width = Math.Max(250, OptionWidth(algorithm, 12));
        algorithm.Margin = new Padding(0, 3, 6, 0);
        int saved = Array.FindIndex(Algorithms, a => a.Value.ToString() == memory.Algorithm);
        algorithm.SelectedIndex = Math.Max(0, saved);
        preview.Method = Algorithms[algorithm.SelectedIndex].Value;
        algorithm.SelectedIndexChanged += (_, _) =>
        {
            if (algorithm.SelectedIndex < 0) return;
            preview.Method = Algorithms[algorithm.SelectedIndex].Value;
            memory.Algorithm = preview.Method.ToString();
            foreach (var (path, status) in preview.ScanRows())
                if (Row(path) is { } row) SetStatus(row, status);
            RefreshSelection();
            FillSuggestions();
            SaveProfile();
        };
        method.Controls.Add(algorithm);
        toolbar = Pair(list, method);
        selectionBar = BuildSelectionBar();
        readingOptions = BuildReadingOptions();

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

        page.Controls.Add(toolbar, 0, 0);
        page.Controls.Add(host, 0, 1);
        page.Controls.Add(readingOptions, 0, 2);
        page.Controls.Add(selectionBar, 0, 3);
        page.Controls.Add(progress, 0, 4);
        page.Controls.Add(progressText, 0, 5);
        page.Controls.Add(currentFile, 0, 6);
        page.Controls.Add(result, 0, 7);
        currentFile.Visible = result.Visible = false;
        currentFile.TextChanged += (_, _) => currentFile.Visible = currentFile.Text.Length != 0;
        result.TextChanged += (_, _) =>
        {
            result.Visible = result.TextLength != 0;
            page.PerformLayout();
        };
        page.Layout += (_, _) =>
        {
            int space = page.ClientSize.Height - toolbar.Height - selectionBar.Height
                - (readingOptions.Visible ? readingOptions.Height : 0)
                - (busy ? progress.Height + progressText.Height : 0)
                - (currentFile.Text.Length > 0 ? currentFile.Height + currentFile.Margin.Vertical : 0);
            outputRow.Height = result.TextLength == 0 ? 0
                : Math.Clamp(space - LogicalToDeviceUnits(140), LogicalToDeviceUnits(58), LogicalToDeviceUnits(124));
        };
        return page;
    }
    Control BuildSuggestPage()
    {
        TableLayoutPanel page = Grid(Auto, Auto, Auto, Fill, Auto, Auto);
        page.Controls.Add(new Label
        {
            Text = L.T("Tarama sabit sürücülerdeki büyük klasörlere bakar ve dosya örnekleriyle seçili yöntemin kazancını tahmin eder. Dosyaları değiştirmez, korunan klasörlere girmez."),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6),
        }, 0, 0);

        FlowLayoutPanel bar = Bar();
        Button scan = Btn(L.T("Bilgisayarı tara"), () => _ = RunScanAsync());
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
    readonly ComboBox chartPeriod = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox chartMode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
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
        TableLayoutPanel page = Grid(Auto, Auto, Auto, Fill, Auto);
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
        chartCaption.ForeColor = Theme.Link;
        chartCaption.Font = new Font(Font.FontFamily, 10, FontStyle.Bold);
        chart.Changed += () => chartCaption.Text = chart.Data.Caption;
        var tip = new ToolTip();
        tip.SetToolTip(chart, Savings.Instructions);
        chart.AccessibleDescription = Savings.Instructions;
        chart.Disposed += (_, _) => tip.Dispose();
        chartBar = Pair(chartCaption, filters);
        historySummary.Font = new Font(Font, FontStyle.Bold);

        history.BeforeExpand += (_, e) => OpenNode(e.Node!);

        FlowLayoutPanel bar = Bar();
        bar.Margin = new Padding(0, 6, 0, 0);
        bar.Controls.Add(Btn(L.T("Seçileni geri aç"), UndoFromHistory));
        bar.Controls.Add(Btn(L.T("Kaydı sil"), DeleteHistoryEntry));
        bar.Controls.Add(Btn(L.T("Geçmişi temizle"), ClearHistory));
        var review = Btn(SpaceReview.Title, () => _ = RecompressLoose(inspect: true));
        var hint = new ToolTip();
        hint.SetToolTip(review, SpaceReview.Hint);
        review.AccessibleDescription = SpaceReview.Hint;
        review.Disposed += (_, _) => hint.Dispose();
        bar.Controls.Add(review);
        bar.Controls.Add(Btn(L.T("Yeniden sıkıştır"), () => _ = RecompressLoose()));
        var weekly = new CheckBox { Text = L.T("Haftada bir kendiliğinden"), AutoSize = true, Margin = new Padding(8, 8, 0, 0), Checked = Schedule.IsOn() };
        weekly.CheckedChanged += (_, _) => SetWeekly(weekly);
        hint.SetToolTip(weekly, Recompress.Hint);
        bar.Controls.Add(weekly);

        page.ColumnCount = 2;
        page.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        page.Controls.Add(historySummary, 0, 0);
        page.Controls.Add(BuildIdleOption(), 1, 0);
        page.Controls.Add(chartBar, 0, 1);
        page.Controls.Add(chart, 0, 2);
        page.Controls.Add(history, 0, 3);
        page.Controls.Add(bar, 0, 4);
        foreach (var row in new Control[] { chartBar, chart, history, bar }) page.SetColumnSpan(row, 2);
        return page;
    }

    Control BuildProtectedPage()
    {
        TableLayoutPanel page = Grid(Auto, Fill, Auto);
        page.Controls.Add(new Label
        {
            Text = L.T("Bu klasörlere hiçbir işlem girmez; seçilen bir klasörün içinde olsalar bile atlanırlar. Sabit olanlar kaldırılamaz."),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6),
        }, 0, 0);
        page.Controls.Add(excluded, 0, 1);
        FlowLayoutPanel bar = Bar();
        bar.Margin = new Padding(0, 6, 0, 0);
        bar.Controls.Add(Btn(L.T("Klasör ekle"), AddProtected));
        bar.Controls.Add(Btn(L.T("Kaldır"), RemoveProtected));
        page.Controls.Add(bar, 0, 2);
        return page;
    }

    // The pixel cube, drawn by tools\Make-Icon.ps1 and packed into the exe.
    static Icon LoadIcon()
    {
        using Stream stream = typeof(MainForm).Assembly.GetManifestResourceStream("RomRedux.ico")!;
        return new Icon(stream);
    }

    // ---------------------------------------------------------------- window

    protected override void OnLoad(EventArgs e)
    {
        foreach (ListView list in new[] { targets, suggestions })
        {
            var spacing = new ImageList { ImageSize = new Size(1, list.LogicalToDeviceUnits(26)) };
            list.SmallImageList = spacing;
            list.Disposed += (_, _) => spacing.Dispose();
        }
        Theme.Apply(this);
        base.OnLoad(e);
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

    void Tell(string text) => MessageBox.Show(this, text, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    bool Ask(string text) => MessageBox.Show(this, text, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    void RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Close();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The approval was refused: stay as we are.
        }
    }

    void OnTick(object? sender, EventArgs e)
    {
        if (++ticks % 25 == 0)
        {
            disks.Reload();
            if (idleReady && !busy) _ = CheckIdleAsync();
        }
        if (!busy || engine is not { } eng) return;
        pause.Enabled = eng.Working && stop.Enabled;
        var state = activity.Read(eng);
        ProgressBarStyle style = state.PerMille.HasValue ? ProgressBarStyle.Blocks : ProgressBarStyle.Marquee;
        if (progress.Style != style) progress.Style = style;
        if (state.PerMille is int value) progress.Value = value;
        progressText.Text = state.Summary;
        currentFile.Text = state.Detail;
        if (scanning) scanStatus.Text = state.Summary + " · " + state.Detail;
    }

    // ---------------------------------------------------------------- the list

    static string Unmeasured => L.T("ölçülmedi");

    ListViewItem NewRow(string path) => new(new[] { path, "–", "–", "–", Unmeasured, LastCompressed(path) }) { Tag = path, Checked = true, ToolTipText = path };

    static void SetStatus(ListViewItem row, string status)
    {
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

    List<string> CheckedPaths() => targets.CheckedItems.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToList();

    void RefreshAdmin() => adminStrip.Visible = !elevated && (tabs.SelectedIndex > 0 || targets.Items.Count > 0);

    void RefreshSelection()
    {
        if (changingList) return;
        bool any = targets.Items.Count != 0;
        welcome.Visible = !any;
        targets.Visible = toolbar.Visible = any;
        selectionBar.Visible = any || busy && !scanning && !updating;
        RefreshAdmin();
        var paths = CheckedPaths();
        disks.Prioritize(paths);
        readingOptions.Visible = any && !busy;
        readingNote.Text = paths.Count == 0 ? "" : preview.IncludesHistory(paths) ? SelectionPreview.SavedHint : recentCheck;
        (selectedCount.Text, totalSize.Text, estimatedGain.Text) = preview.Summary(paths, targets.Items.Count, measuring);
        remove.Enabled = !busy && targets.SelectedItems.Count > 0;
        measure.Enabled = compress.Enabled = decompress.Enabled = !busy && paths.Count > 0;
        measure.Visible = compress.Visible = decompress.Visible = !busy;
        pause.Visible = busy && !scanning && !measuring && !updating;
        stop.Visible = busy && !updating;
        progress.Visible = progressText.Visible = busy;
    }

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

    void RemoveSelected()
    {
        if (targets.SelectedItems.Count == 0) return;
        foreach (ListViewItem item in targets.SelectedItems.Cast<ListViewItem>().ToList())
        {
            preview.Forget((string)item.Tag!);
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
        stop.Enabled = stopScan.Enabled = pause.Enabled = false;
    }

    /// <summary>Pauses a compress or decompress run after the files in hand, or lets it go on.</summary>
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
        autoMeasure.Enabled = !on && memory.CanProcess;
        if (on) activity = new Activity();
        foreach (Button button in idleButtons) button.Enabled = !on;
        algorithm.Enabled = !on;
        stop.Enabled = stopScan.Enabled = on;
        pause.Enabled = false;
        pause.Text = L.T("Duraklat");
        progress.Style = on ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
        if (on) progress.Value = 0; else currentFile.Text = "";
        if (!on) measuring = false;
        RefreshSelection();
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
            if (token.IsCancellationRequested || running.Count > 0 && !Ask(RunningWarning(running)))
            {
                cts.Dispose();
                cts = null;
                SetBusy(false);
                if (closeWhenDone) Close();
                return;
            }
        }
        Engine eng = engine = memory.CreateEngine();
        Algorithm method = Algorithms[algorithm.SelectedIndex].Value;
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
                        LogicalBytes = r.Unavailable ? null : r.Logical,
                        PackedFiles = r.PackedAfter(action == "compress"),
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
                if (approved != null) idle.Reset(postpone: true);
                SaveProfile();
                FillHistory();
                FillSuggestions();
                result.Text = Summary(action, results, eng, took, report);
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

    Form ReviewDialog(SpaceReview review)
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
        string summary = L.T("Özet");
        var pages = new TabControl { Dock = DockStyle.Fill };
        var overview = Reading(review.Summary, summary);
        overview.Font = new Font(Font.FontFamily, 10.5f);
        var metrics = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        for (int i = 0; i < review.Metrics.Length; ++i)
        {
            var metric = review.Metrics[i];
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / review.Metrics.Length));
            var cell = new Panel
            {
                Dock = DockStyle.Fill, MinimumSize = new Size(0, LogicalToDeviceUnits(84)), BackColor = Theme.Soft,
                Padding = new Padding(12, 6, 8, 6), Margin = new Padding(0, 0, i == 2 ? 0 : 6, 12),
            };
            var amount = new Label
            {
                Text = metric.Value, Font = new Font(Font.FontFamily, 14f, FontStyle.Bold), ForeColor = Theme.Link,
                AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
            };
            var caption = new Label
            {
                Text = metric.Label, ForeColor = Theme.Ink, Dock = DockStyle.Top, Height = LogicalToDeviceUnits(35),
                UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft,
            };
            cell.Controls.Add(amount);
            cell.Controls.Add(caption);
            metrics.Controls.Add(cell, i, 0);
        }
        var summaryPage = Grid(Auto, Fill);
        summaryPage.Controls.Add(metrics, 0, 0);
        summaryPage.Controls.Add(overview, 0, 1);
        bool showMetrics = false;
        void FitSummary()
        {
            bool roomy = review.Metrics.Length > 0 && box.ClientSize.Width >= LogicalToDeviceUnits(695)
                && box.ClientSize.Height >= LogicalToDeviceUnits(405);
            metrics.Visible = roomy;
            if (showMetrics == roomy) return;
            showMetrics = roomy;
            overview.Text = roomy ? review.Overview : review.Summary;
            overview.Select(0, 0);
        }
        box.ClientSizeChanged += (_, _) => FitSummary();
        FitSummary();
        pages.TabPages.Add(Page(summary, summaryPage));
        var list = Grid(Auto, Fill);
        var filter = new TextBox { Dock = DockStyle.Top, PlaceholderText = SpaceReview.Filter,
            AccessibleName = SpaceReview.Filter, Margin = new Padding(0, 0, 0, 10) };
        var detail = Reading(review.Details(), SpaceReview.Order);
        filter.TextChanged += (_, _) => detail.Text = review.Details(filter.Text);
        list.Controls.Add(filter, 0, 0);
        list.Controls.Add(detail, 0, 1);
        pages.TabPages.Add(Page(SpaceReview.Order, list));
        var layout = Grid(Fill, Auto);
        var close = Btn(L.T("Tamam"), box.Close, idleOnly: false);
        close.Anchor = AnchorStyles.Right;
        box.CancelButton = close;
        layout.Controls.Add(pages, 0, 0);
        layout.Controls.Add(close, 0, 1);
        box.Controls.Add(layout);
        Theme.Apply(box);
        return box;
    }

    // Reviewing is always read-only. Recompression is a separate action, with a
    // fresh, protected scan both before the question and after confirmation.
    async Task RecompressLoose(bool inspect = false)
    {
        if (busy) return;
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
            tabs.SelectedIndex = 0;
            SetBusy(true);
            Engine eng = engine = memory.CreateEngine();
            cts = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            progressText.Text = L.T("Taranıyor");
            try
            {
                if (inspect)
                {
                    review = await Task.Run(() => SpaceReview.Measure(memory, eng, candidates, token));
                    token.ThrowIfCancellationRequested();
                    preview.StartMeasurement(candidates);
                    recentCheck = "";
                    foreach (var row in review.Rows) ShowRow(row.Current, "measure", false);
                    result.Text = review.Summary;
                }
                else
                {
                    Algorithm chosen = Algorithms[algorithm.SelectedIndex].Value;
                    loose = await Task.Run(() => Recompress.Prepare(memory, eng, token, chosen));
                    token.ThrowIfCancellationRequested();
                    if (loose.Count == 0)
                        Tell(L.F("{0} hedef kontrol edildi. Yeniden sıkıştırma adayı bulunamadı.", candidates.Count) + "\n\n" + Recompress.Hint);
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
                result.Text = e.Message;
            }
            finally
            {
                SetBusy(false);
                engine = null;
                cts.Dispose();
                cts = null;
                progressText.Text = L.T("Hazır");
                disks.Reload();
            }
        }
        if (closeWhenDone) { Close(); return; }
        if (review != null)
        {
            using var box = ReviewDialog(review);
            box.ShowDialog(this);
            return;
        }
        if (loose == null || loose.Count == 0) return;
        if (!Ask(L.F("{0} hedefte {1:N0} uygun dosya var. Toplam boyut {2}. Kazanç daha düşük olabilir.\n\n{3}\n\nYeniden sıkıştırılsın mı?",
                loose.Count, loose.Sum(r => (long)r.Files), Fmt.Bytes(Savings.Clamp(loose.Sum(r => (decimal)r.Bytes))),
                string.Join("\n", loose.OrderByDescending(r => r.Bytes).Take(8).Select(r => r.Path)))))
            return;
        await RunChecked("compress", loose.Select(r => r.Path).ToList(), null, loose);
    }

    bool settingWeekly;

    void SetWeekly(CheckBox box)
    {
        if (settingWeekly) return;
        if (box.Checked && !SaveProfile())
        {
            settingWeekly = true;
            box.Checked = Schedule.IsOn();
            settingWeekly = false;
            return;
        }
        if (Schedule.Set(box.Checked, elevated) is { } why)
        {
            Tell(L.T("Haftalık görev ayarlanamadı:\n\n") + why);
            settingWeekly = true;
            box.Checked = Schedule.IsOn();
            settingWeekly = false;
        }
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

    string Summary(string action, List<TargetResult> results, Engine eng, TimeSpan elapsed, RunReport report)
    {
        bool compress = action == "compress";
        long before = results.Sum(r => r.DiskBefore), after = results.Sum(r => r.DiskAfter);
        int changed = results.Sum(r => r.Changed), skipped = results.Sum(r => r.Skipped), failed = results.Sum(r => r.Failed);

        var text = new StringBuilder();
        text.AppendLine(L.F("{0} {1} · {2} hedef · süre {3}", (compress ? L.T("Sıkıştırma") : L.T("Geri açma")), (eng.Cancelled ? L.T("durduruldu") : L.T("bitti")), results.Count, Fmt.Duration(elapsed)));
        text.AppendLine(compress
            ? L.F("Diskte: {0} → {1} · kazanç {2} ({3})", Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(before - after), Fmt.Percent(before - after, before))
            : L.F("Diskte: {0} → {1} · {2} geri doldu", Fmt.Bytes(before), Fmt.Bytes(after), Fmt.Bytes(after - before)));
        text.AppendLine(L.F("Dosyalar: {0:N0} {1} · {2:N0} atlandı · {3:N0} başarısız", changed, (compress ? L.T("sıkıştırıldı") : L.T("geri açıldı")), skipped, failed));
        foreach (var (drive, free, now) in report.Free)
            text.AppendLine(L.F("Boş alan ({0}): {1} → {2}", drive.TrimEnd('\\'), Fmt.Bytes(free), Fmt.Bytes(now)));
        if (compress && skipped > 0)
            text.AppendLine(L.T("Atlananlar: küçük, zaten sıkıştırılmış ya da sıkışmayan türde (video, resim, arşiv) dosyalar."));
        if (failed > 0)
        {
            if (eng.AccessDenied > 0 && !elevated)
                text.AppendLine(L.F("{0:N0} dosyaya erişim reddedildi: yönetici olarak yeniden başlatıp tekrar dene.", eng.AccessDenied));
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
    (string Text, Color Color, int Rank) Verdict(Suggestion s)
    {
        if (s.NeedsEstimate) return (SelectionPreview.Rescan, Theme.Warn, 2);
        if (s.EstimatedGain <= 0) return (L.T("Bu yöntemle kazanç beklenmiyor."), Theme.Warn, 2);
        long changed = s.Logical > 0 ? 100 * s.RecentBytes / s.Logical : 0;
        string text = changed < 20 ? L.T("Uygun")
            : changed < 50 ? L.F("Kısmen: 14 günde %{0}'i değişti, o kısım geri açılır", changed)
            : L.F("Önerilmez: 14 günde %{0}'i değişti, kazanç kalmaz", changed);
        Color color = changed < 20 ? Color.Empty
            : changed < 50 ? Theme.Warn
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
        long net = Savings.Clamp(memory.History.Sum(h => (decimal)h.Before - h.After));
        HistoryEntry? last = memory.History.LastOrDefault(h => h.Action == "compress");
        historySummary.Text = runs.Count == 0
            ? L.T("Bu bilgisayarda henüz işlem yapılmadı.")
            : L.F("İşlem geçmişinde net kazanç {0} · {1} işlem · ", Fmt.Bytes(net), runs.Count) +
              (last == null ? L.T("henüz sıkıştırma yok") : L.F("son sıkıştırma: {0}", Date(last.When)));
        foreach (ListViewItem row in targets.Items) row.SubItems[5].Text = LastCompressed((string)row.Tag!);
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
        ShowProtectionState();
        if (left > 0) Tell(L.F("{0:N0} rapor dosyası silinemedi; kayıtlar silindi.", left));
        FillHistory();
    }

    void FillProtected()
    {
        excluded.Items.Clear();
        foreach (string path in Engine.BuiltInProtected) excluded.Items.Add(path + L.T("   (sabit)"));
        foreach (string path in memory.Excluded) excluded.Items.Add(path);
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
        int index = excluded.SelectedIndex - Engine.BuiltInProtected.Length;
        if (index < 0 || index >= memory.Excluded.Count) return;
        string path = memory.Excluded[index];
        InvalidateReadings(memory.Targets);
        memory.Excluded.RemoveAt(index);
        if (!SaveProfile() && !memory.NeedsReview) memory.Excluded.Insert(index, path);
        FillProtected();
        FillSuggestions();
    }
}
