using System.Diagnostics;
using System.Security.Principal;
using System.Text;

namespace RomRedux;

public sealed class MainForm : Form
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
    readonly DiskPanel disks = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 0, 3, 6) };
    readonly TabControl tabs = new ThemedTabs { Dock = DockStyle.Fill };
    readonly ListView targets = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, AllowDrop = true };
    readonly TreeView history = new() { Dock = DockStyle.Fill, HideSelection = false };
    readonly ListView suggestions = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false };
    readonly ListBox excluded = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly ComboBox algorithm = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250, Margin = new Padding(0, 3, 10, 0) };
    readonly ProgressBar progress = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right, Height = 20, Maximum = 1000 };
    readonly Label progressText = Line();
    readonly Label currentFile = Line();
    readonly Label historySummary = Line();
    readonly Label scanSummary = Line();
    readonly Label scanStatus = Line();
    readonly Label pickSummary = Line();
    readonly TextBox result = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
    readonly System.Windows.Forms.Timer tick = new() { Interval = 200 };
    readonly List<Button> idleButtons = [];
    readonly Button stop, stopScan, pause;

    Engine? engine;
    CancellationTokenSource? cts;
    bool busy, scanning, closeWhenDone;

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

        Text = elevated ? Title + L.T(" (yönetici)") : Title;
        Font = new Font("Segoe UI", 9f);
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
        scanStatus.ForeColor = SystemColors.GrayText;
        currentFile.ForeColor = SystemColors.GrayText;

        var root = Grid(Auto, Auto, Auto, Fill, Auto);
        root.Padding = new Padding(10);
        root.Controls.Add(disks, 0, 0);
        root.Controls.Add(BuildAdminStrip(), 0, 1);
        root.Controls.Add(BuildUpdateStrip(), 0, 2);
        tabs.TabPages.Add(Page(L.T("Sıkıştır"), BuildCompressPage()));
        tabs.TabPages.Add(Page(L.T("Öneriler"), BuildSuggestPage()));
        tabs.TabPages.Add(Page(L.T("Hafıza"), BuildHistoryPage()));
        tabs.TabPages.Add(Page(L.T("Korunanlar"), BuildProtectedPage()));
        root.Controls.Add(tabs, 0, 3);
        root.Controls.Add(BuildVersionBar(), 0, 4);
        Controls.Add(root);

        foreach (string path in memory.Targets) targets.Items.Add(NewRow(path));
        FillSuggestions();
        FillHistory();
        FillProtected();
        progressText.Text = L.T("Hazır");
        result.Text = Updater.JustUpdated
            ? L.F("RomRedux {0} sürümüne güncellendi. Liste, hafıza ve Korunanlar olduğu gibi duruyor.", Updater.CurrentText)
            : L.T("Klasör ekle ile başla ya da klasörleri listeye sürükle. İşaretli olanlar ölçülür ve sıkıştırılır.");
        tick.Tick += OnTick;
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
        var page = new TabPage(title) { UseVisualStyleBackColor = true, Padding = new Padding(8) };
        page.Controls.Add(content);
        return page;
    }

    static Label Line() => new()
    {
        AutoSize = false,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Height = 22,
        AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    static FlowLayoutPanel Bar() => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 0, 2),
    };

    Button Btn(string text, Action click, bool idleOnly = true)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 3, 8, 3),
            Margin = new Padding(0, 0, 6, 6),
            UseVisualStyleBackColor = true,
        };
        button.Click += (_, _) => click();
        if (idleOnly) idleButtons.Add(button);
        return button;
    }

    Control BuildAdminStrip()
    {
        FlowLayoutPanel strip = Bar();
        strip.WrapContents = false;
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

    // ---------------------------------------------------------------- update

    readonly FlowLayoutPanel updateStrip = Bar();
    readonly Label updateText = new() { AutoSize = true, Margin = new Padding(0, 8, 10, 0), ForeColor = Theme.Link };
    Release? offered;
    bool updating;

    Control BuildUpdateStrip()
    {
        updateStrip.WrapContents = false;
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
        FlowLayoutPanel bar = Bar();
        bar.WrapContents = false;
        bar.Margin = new Padding(3, 4, 3, 0);
        bar.Controls.Add(new Label
        {
            Text = L.F("RomRedux {0}", Updater.CurrentText),
            AutoSize = true,
            Margin = new Padding(0, 8, 10, 0),
            ForeColor = SystemColors.GrayText,
        });
        bar.Controls.Add(Btn(L.T("Güncellemeye bak"), () => _ = CheckUpdate(manual: true), idleOnly: false));
        bar.Controls.Add(checkNote);
        bar.Controls.Add(new Label { Text = L.T("Dil:"), AutoSize = true, Margin = new Padding(16, 8, 4, 0) });
        var language = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, Margin = new Padding(0, 4, 0, 0) };
        foreach (var (_, name) in L.Languages) language.Items.Add(name);
        language.SelectedIndex = Array.FindIndex(L.Languages, l => l.Code == L.Code);
        language.SelectedIndexChanged += (_, _) => ChangeLanguage(language);
        bar.Controls.Add(language);
        bar.Controls.Add(new Label { Text = L.T("Tema:"), AutoSize = true, Margin = new Padding(12, 8, 4, 0) });
        var theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 4, 0, 0) };
        foreach (var (_, name) in Theme.Choices) theme.Items.Add(L.T(name));
        theme.Width = Theme.Choices.Max(c => TextRenderer.MeasureText(L.T(c.Name), Font).Width) + SystemInformation.VerticalScrollBarWidth + 16;
        theme.SelectedIndex = Math.Max(0, Array.FindIndex(Theme.Choices, c => c.Code == memory.Theme));
        theme.SelectedIndexChanged += (_, _) => ChangeTheme(theme);
        bar.Controls.Add(theme);
        return bar;
    }

    readonly Label checkNote = new() { AutoSize = true, Margin = new Padding(4, 8, 0, 0), ForeColor = SystemColors.GrayText };

    /// <summary>Like the language: kept at once, shown from the next start, which the window offers now.</summary>
    void ChangeTheme(ComboBox box)
    {
        string code = Theme.Choices[box.SelectedIndex].Code;
        if (code == memory.Theme) return;
        memory.Theme = code;
        memory.Save();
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
        memory.Save();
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
            if (manual) Tell(L.F("Bu en son sürüm: RomRedux {0}.", Updater.CurrentText));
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
            updateText.Text = progressText.Text = $"{head} · %{f * 100:0}";
        });
        // Saved before the swap too: the save's libraries are then loaded while the old exe is still in place.
        memory.Save();
        try
        {
            await Updater.Install(release, report);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            updating = false;
            SetBusy(false);
            progressText.Text = L.T("Hazır");
            updateText.Text = L.F("Yeni sürüm var: RomRedux {0} (bu kopya {1}).", release.Version.ToString(3), Updater.CurrentText);
            Tell(L.T("Güncelleme yapılamadı; bu kopya olduğu gibi duruyor.\n\n") + e.Message);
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
            Tell(L.T("Yeni sürüm kuruldu ama açılamadı; RomRedux'u kapatıp yeniden aç.\n\n") + e.Message);
            return;
        }
        Close();
    }

    Control BuildCompressPage()
    {
        TableLayoutPanel page = Grid(Auto, Fill, Auto, Auto, Auto, new RowStyle(SizeType.Absolute, 124));

        FlowLayoutPanel bar = Bar();
        bar.Controls.Add(Btn(L.T("Klasör ekle"), AddFolder));
        bar.Controls.Add(Btn(L.T("Dosya ekle"), AddFile));
        bar.Controls.Add(Btn(L.T("Listeden kaldır"), RemoveSelected));
        bar.Controls.Add(Btn(L.T("Ölç"), () => Start("measure")));
        bar.Controls.Add(new Label { Text = L.T("Yöntem:"), AutoSize = true, Margin = new Padding(12, 8, 4, 0) });
        foreach (var (_, label) in Algorithms) algorithm.Items.Add(label);
        // As wide as the longest method in this language, so the chosen one is never cut.
        algorithm.Width = Math.Max(250, Algorithms.Max(a => TextRenderer.MeasureText(a.Label, Font).Width) + SystemInformation.VerticalScrollBarWidth + 12);
        int saved = Array.FindIndex(Algorithms, a => a.Value.ToString() == memory.Algorithm);
        algorithm.SelectedIndex = Math.Max(0, saved);
        algorithm.SelectedIndexChanged += (_, _) =>
        {
            memory.Algorithm = Algorithms[algorithm.SelectedIndex].Value.ToString();
            memory.Save();
        };
        bar.Controls.Add(algorithm);
        Button compress = Btn(L.T("Sıkıştır"), () => Start("compress"));
        compress.Font = new Font(Font, FontStyle.Bold);
        bar.Controls.Add(compress);
        bar.Controls.Add(Btn(L.T("Geri aç"), () => Decompress(CheckedPaths())));
        bar.Controls.Add(pause);
        bar.Controls.Add(stop);

        targets.Columns.Add(L.T("Klasör / dosya"), 340);
        targets.Columns.Add(L.T("Boyut"), 90, HorizontalAlignment.Right);
        targets.Columns.Add(L.T("Diskte"), 90, HorizontalAlignment.Right);
        targets.Columns.Add(L.T("Kazanç"), 140, HorizontalAlignment.Right);
        targets.Columns.Add(L.T("Durum"), 190);
        targets.Columns.Add(L.T("Son sıkıştırma"), 120);
        targets.DragEnter += (_, e) =>
        {
            if (!busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };
        targets.DragDrop += (_, e) =>
        {
            if (!busy && e.Data?.GetData(DataFormats.FileDrop) is string[] paths) AddTargets(paths);
        };

        page.Controls.Add(bar, 0, 0);
        page.Controls.Add(targets, 0, 1);
        page.Controls.Add(progress, 0, 2);
        page.Controls.Add(progressText, 0, 3);
        page.Controls.Add(currentFile, 0, 4);
        page.Controls.Add(result, 0, 5);
        return page;
    }

    Control BuildSuggestPage()
    {
        TableLayoutPanel page = Grid(Auto, Auto, Auto, Fill, Auto, Auto);
        page.Controls.Add(new Label
        {
            Text = L.T("Tarama sabit sürücülerdeki büyük klasörlere bakar, dosyalardan örnek okuyup LZX ile açılacak yeri tahmin eder. Hiçbir dosyayı değiştirmez, Korunanlar'a girmez."),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6),
        }, 0, 0);

        FlowLayoutPanel bar = Bar();
        Button scan = Btn(L.T("Bilgisayarı tara"), () => _ = RunScanAsync());
        scan.Font = new Font(Font, FontStyle.Bold);
        bar.Controls.Add(scan);
        bar.Controls.Add(Btn(L.T("Tüm önerilenleri seç"), CheckAdvised));
        bar.Controls.Add(Btn(L.T("Seçimi temizle"), UncheckSuggestions));
        bar.Controls.Add(Btn(L.T("İşaretlileri listeye ekle"), AddSuggested));
        bar.Controls.Add(Btn(L.T("İşaretlileri korunanlara al"), ProtectSuggested));
        bar.Controls.Add(stopScan);

        scanSummary.Font = new Font(Font, FontStyle.Bold);
        int[] widths = [320, 90, 95, 140, 325];
        for (int i = 0; i < SuggestTitles.Length; i++)
            suggestions.Columns.Add(SuggestTitles[i], widths[i], i is 1 or 2 or 3 ? HorizontalAlignment.Right : HorizontalAlignment.Left);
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

    Control BuildHistoryPage()
    {
        TableLayoutPanel page = Grid(Auto, Fill, Auto);
        historySummary.Font = new Font(Font, FontStyle.Bold);

        history.BeforeExpand += (_, e) => OpenNode(e.Node!);

        FlowLayoutPanel bar = Bar();
        bar.Margin = new Padding(0, 6, 0, 0);
        bar.Controls.Add(Btn(L.T("Seçileni geri aç"), UndoFromHistory));
        bar.Controls.Add(Btn(L.T("Kaydı sil"), DeleteHistoryEntry));
        bar.Controls.Add(Btn(L.T("Geçmişi temizle"), ClearHistory));
        bar.Controls.Add(Btn(L.T("Gevşeyenleri yeniden sıkıştır"), () => _ = RecompressLoose()));
        var weekly = new CheckBox { Text = L.T("Haftada bir kendiliğinden"), AutoSize = true, Margin = new Padding(8, 8, 0, 0), Checked = Schedule.IsOn() };
        weekly.CheckedChanged += (_, _) => SetWeekly(weekly);
        bar.Controls.Add(weekly);

        page.Controls.Add(historySummary, 0, 0);
        page.Controls.Add(history, 0, 1);
        page.Controls.Add(bar, 0, 2);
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
        Theme.Apply(this);
        base.OnLoad(e);
        disks.Reload();
        tick.Start();
        _ = CheckUpdate(manual: false);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy)
        {
            e.Cancel = true;
            if (!closeWhenDone && Ask(L.T("İşlem sürüyor. Durdurulup kapatılsın mı?\n\nBiten dosyalar olduğu gibi kalır, yarım dosya olmaz.")))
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
        if (++ticks % 25 == 0) disks.Reload();
        if (!busy || engine is not { } eng) return;
        pause.Enabled = eng.Working && stop.Enabled;
        if (!eng.Working)
        {
            progressText.Text = L.F("{0} · {1:N0} dosya", L.T(eng.Phase), eng.ScannedFiles);
            if (scanning) scanStatus.Text = $"{progressText.Text} · {eng.CurrentFile}";
            return;
        }
        long total = Interlocked.Read(ref eng.TotalBytes), done = Interlocked.Read(ref eng.DoneBytes);
        if (progress.Style != ProgressBarStyle.Blocks) progress.Style = ProgressBarStyle.Blocks;
        progress.Value = total > 0 ? (int)Math.Min(progress.Maximum, done * progress.Maximum / total) : progress.Maximum;
        TimeSpan spent = eng.Work.Elapsed;
        string left = done > 0 && done < total && spent.TotalSeconds >= 3
            ? L.T(" · kalan ~") + Fmt.Duration(TimeSpan.FromSeconds(spent.TotalSeconds * (total - done) / done))
            : "";
        if (eng.Paused) left = "";
        progressText.Text = L.F("{0} · {1} · {2} / {3} · {4:N0} / {5:N0} dosya · geçen {6}{7}", eng.Paused ? L.T("Duraklatıldı") : L.T(eng.Phase), Fmt.Percent(done, total), Fmt.Bytes(done), Fmt.Bytes(total), eng.DoneFiles, eng.TotalFiles, Fmt.Duration(spent), left);
        currentFile.Text = eng.Paused ? L.T("Kaldığı dosyadan devam etmek için Devam et'e bas.") : eng.CurrentFile;
    }

    // ---------------------------------------------------------------- the list

    static string Unmeasured => L.T("ölçülmedi");

    ListViewItem NewRow(string path) => new(new[] { path, "–", "–", "–", Unmeasured, LastCompressed(path) }) { Tag = path, Checked = true };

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

    void SaveTargets()
    {
        memory.Targets = targets.Items.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToList();
        memory.Save();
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
        return new Engine(memory.Excluded).IsProtected(path) ? L.T("Bu yol Korunanlar listesinde.") : null;
    }

    void AddTargets(IEnumerable<string> paths, bool measure = true)
    {
        var added = new List<string>();
        foreach (string raw in paths)
        {
            string path;
            try { path = Path.GetFullPath(raw); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (Row(path) != null || (!Directory.Exists(path) && !File.Exists(path))) continue;
            if (Refusal(path) is { } why)
            {
                Tell($"{path}\n\n{why}");
                continue;
            }
            targets.Items.Add(NewRow(path));
            added.Add(path);
        }
        if (added.Count == 0) return;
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
        foreach (ListViewItem item in targets.SelectedItems.Cast<ListViewItem>().ToList()) targets.Items.Remove(item);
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
        foreach (Button button in idleButtons) button.Enabled = !on;
        algorithm.Enabled = !on;
        stop.Enabled = stopScan.Enabled = on;
        pause.Enabled = false;
        pause.Text = L.T("Duraklat");
        progress.Style = on ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
        if (on) progress.Value = 0; else currentFile.Text = "";
    }

    static string RunningWarning(List<string> running) =>
        L.F("Bu klasörlerden çalışan program var: {0}{1}.\n\nAçık bir programın dosyaları \"kullanımda\" diye atlanır, hiçbiri bozulmaz; ama en çok yeri programı kapatıp sonra başlatmak açar. Yine de şimdi başlansın mı?", string.Join(", ", running.Take(8)), (running.Count > 8 ? L.F(" ve {0} tane daha", running.Count - 8) : ""));

    async Task RunAsync(string action, IReadOnlyList<string> paths)
    {
        if (busy || paths.Count == 0) return;
        // Busy from the first moment: the look for running programs takes a while and a second click must wait for it.
        SetBusy(true);
        if (action != "measure" && await Task.Run(() => Engine.RunningFrom(paths)) is { Count: > 0 } running &&
            !Ask(RunningWarning(running)))
        {
            SetBusy(false);
            return;
        }
        Engine eng = engine = new Engine(memory.Excluded);
        cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        Algorithm method = Algorithms[algorithm.SelectedIndex].Value;
        Dictionary<string, long> freeBefore = paths.Select(p => Path.GetPathRoot(p)!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(d => d, FreeOf);
        foreach (string path in paths)
        {
            if (Row(path) is { } row) row.SubItems[4].Text = action == "measure" ? L.T("ölçülüyor…") : L.T("işleniyor…");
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
                        Files = r.Files,
                        Changed = r.Changed,
                        Skipped = r.Skipped,
                        Failed = r.Failed,
                        Seconds = Math.Round(took.TotalSeconds / results.Count, 1),
                        Cancelled = eng.Cancelled,
                    });
                }
                // A compressed folder is no longer a candidate; its estimate would only mislead.
                if (action == "compress" && !eng.Cancelled)
                    memory.Suggestions.RemoveAll(s => paths.Contains(s.Path, StringComparer.OrdinalIgnoreCase));
                memory.Save();
                FillHistory();
                FillSuggestions();
                result.Text = Summary(action, results, eng, took, report);
            }
        }
        else
        {
            foreach (string path in paths)
            {
                if (Row(path) is { } row) row.SubItems[4].Text = L.T("yapılmadı");
            }
            result.Text = problem;
        }

        SetBusy(false);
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

    /// <summary>Measures the targets RomRedux compressed last; the loosened ones are compressed again after one question.</summary>
    async Task RecompressLoose()
    {
        if (busy) return;
        List<string> candidates = Recompress.Candidates(memory);
        if (candidates.Count == 0)
        {
            Tell(L.T("Listede RomRedux'ün sıkıştırdığı bir hedef yok."));
            return;
        }
        tabs.SelectedIndex = 0;
        SetBusy(true);
        Engine eng = engine = new Engine(memory.Excluded);
        cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        List<TargetResult>? loose = null;
        try
        {
            loose = Recompress.Loose(await Task.Run(() => eng.Measure(candidates, token)));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            result.Text = e.Message;
        }
        SetBusy(false);
        engine = null;
        cts.Dispose();
        cts = null;
        progressText.Text = L.T("Hazır");
        if (loose == null) return;
        if (loose.Count == 0)
        {
            Tell(L.F("{0} hedefe bakıldı; gevşeyen yok.", candidates.Count));
            return;
        }
        if (!Ask(L.F("{0} hedef gevşemiş: {1:N0} dosya ({2}) yeniden sıkışmamış halde.\n\n{3}\n\nŞimdi yeniden sıkıştırılsın mı?",
                loose.Count, loose.Sum(r => r.LooseFiles), Fmt.Bytes(loose.Sum(r => r.Loose)), string.Join("\n", loose.Take(8).Select(r => r.Path)))))
            return;
        await RunAsync("compress", loose.Select(r => r.Path).ToList());
    }

    bool settingWeekly;

    void SetWeekly(CheckBox box)
    {
        if (settingWeekly) return;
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
        long saved = r.Logical - r.DiskAfter;
        row.SubItems[1].Text = Fmt.Bytes(r.Logical);
        row.SubItems[2].Text = Fmt.Bytes(r.DiskAfter);
        row.SubItems[3].Text = saved > 0 ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, r.Logical)})" : "–";
        string done = action == "compress" ? L.T("sıkıştırıldı") : L.T("geri açıldı");
        row.SubItems[4].Text =
            r.Files == 0 ? L.T("dosya yok ya da erişilemedi")
            : action == "measure" && saved > 0 && r.LooseFiles > 0 ? L.F("gevşemiş: {0:N0} dosya ({1}) sıkışmamış", r.LooseFiles, Fmt.Bytes(r.Loose))
            : action == "measure" ? (saved > 0 ? L.T("sıkıştırılmış") : L.T("sıkıştırılmamış"))
            : cancelled ? L.T("durduruldu, yarım kaldı")
            : r.Failed > 0 ? L.F("{0}, {1:N0} başarısız", done, r.Failed)
            : done;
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
        SetBusy(true);
        scanning = true;
        Engine eng = engine = new Engine(memory.Excluded);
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
            memory.Save();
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
        long changed = s.Logical > 0 ? 100 * s.RecentBytes / s.Logical : 0;
        string text = changed < 20 ? L.T("Uygun")
            : changed < 50 ? L.F("Kısmen: 14 günde %{0}'i değişti, o kısım geri açılır", changed)
            : L.F("Önerilmez: 14 günde %{0}'i değişti, kazanç kalmaz", changed);
        Color color = changed < 20 ? SystemColors.WindowText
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
        var marked = new HashSet<string>(
            suggestions.CheckedItems.Cast<ListViewItem>().Select(i => ((Suggestion)i.Tag!).Path), StringComparer.OrdinalIgnoreCase);
        // A folder that is in the compress list is no longer a suggestion; it comes back when it leaves that list.
        var rows = memory.Suggestions.Where(s => Directory.Exists(s.Path) && Row(s.Path) == null).Select(s => (Folder: s, Verdict: Verdict(s))).ToList();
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
            suggestions.Items.Add(new ListViewItem(new[]
            {
                s.Path,
                Fmt.Bytes(s.Logical),
                Fmt.Bytes(s.Compressible),
                $"≈ {Fmt.Bytes(s.EstimatedGain)} ({Fmt.Percent(s.EstimatedGain, s.Logical)})",
                verdict.Text,
            })
            { Tag = s, ForeColor = verdict.Color, Checked = marked.Contains(s.Path) });
        }
        for (int i = 0; i < SuggestTitles.Length; i++)
            suggestions.Columns[i].Text = SuggestTitles[i] + (i != suggestSort ? "" : suggestDescending ? " ▼" : " ▲");
        suggestions.EndUpdate();
        ShowPicked();
        string when = (memory.ScanDate is { } scanned ? Fmt.When(scanned) : "");
        scanSummary.Text =
            memory.ScanDate == null ? L.T("Henüz tarama yapılmadı.")
            : suggestions.Items.Count == 0 ? L.F("Son tarama: {0} · sıkıştırmaya değer klasör bulunamadı", when)
            : L.F("Son tarama: {0} · {1} aday · önerilmeyenler dışında tahmini kazanç ≈ {2}", when, suggestions.Items.Count, Fmt.Bytes(total));
    }

    /// <summary>Says under the list what the ticked rows add up to.</summary>
    void ShowPicked()
    {
        List<Suggestion> picked = suggestions.CheckedItems.Cast<ListViewItem>().Select(i => (Suggestion)i.Tag!).ToList();
        pickSummary.Text = picked.Count == 0 ? L.T("İşaretli klasör yok.")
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
            long saved = s.Logical - s.OnDisk;
            row.SubItems[1].Text = Fmt.Bytes(s.Logical);
            row.SubItems[2].Text = Fmt.Bytes(s.OnDisk);
            row.SubItems[3].Text = saved > 0 ? $"{Fmt.Bytes(saved)} ({Fmt.Percent(saved, s.Logical)})" : "–";
            row.SubItems[4].Text = L.F("taramadan · tahmini ≈ {0}", Fmt.Bytes(s.EstimatedGain));
        }
        UncheckSuggestions();
        FillSuggestions();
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
        SaveTargets();
        FillProtected();
        FillSuggestions();
        scanStatus.Text = L.F("{0} klasör Korunanlar'a alındı.", paths.Count);
    }

    // ---------------------------------------------------------------- memory

    // Stands in for a node's children until the node is opened: a report is read only when someone looks at it.
    static readonly object Pending = new();
    static Color FailedColor => Theme.Bad;

    /// <summary>One line per run, newest first; a run opens into its report. Runs that were open stay open.</summary>
    void FillHistory()
    {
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

        long net = memory.History.Sum(h => h.Before - h.After);
        HistoryEntry? last = memory.History.LastOrDefault(h => h.Action == "compress");
        historySummary.Text = runs.Count == 0
            ? L.T("Bu bilgisayarda henüz işlem yapılmadı.")
            : L.F("Bu bilgisayarda RomRedux'ün açtığı yer: {0} · {1} işlem · ", Fmt.Bytes(net), runs.Count) +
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
        string run = picked[0].Run;
        foreach (HistoryEntry h in picked) memory.History.Remove(h);
        if (!memory.History.Any(h => h.Run == run)) memory.DeleteReport(run);
        memory.Save();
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
        if (!memory.Save()) Tell(L.T("Hafıza dosyası yazılamadı; geçmiş yalnızca bu oturumda silindi."));
        else if (left > 0) Tell(L.F("{0:N0} rapor dosyası silinemedi; kayıtlar silindi.", left));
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
