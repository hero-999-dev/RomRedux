namespace RomRedux;

public sealed partial class MainForm
{
    readonly IdleSavings idle = new();
    readonly CheckBox idleOption = new ThemedCheck { AutoSize = true, Margin = new Padding(6, 3, 0, 3) };
    readonly ToolTip idleTip = new();
    readonly FlowLayoutPanel idleStrip = Bar();
    readonly Label idleMessage = new() { AutoSize = true, Margin = new Padding(0, 7, 10, 4), UseMnemonic = false };
    Button reviewIdle = null!, laterIdle = null!, stopIdle = null!;
    bool idleReady;

    CheckBox BuildIdleOption()
    {
        idleOption.Text = IdleSavings.Option;
        idleOption.Checked = memory.SuggestWhenIdle;
        idleOption.CheckedChanged += (_, _) =>
        {
            bool enabled = idleOption.Checked;
            if (enabled == memory.SuggestWhenIdle) return;
            if (Locked || !memory.CanProcess) { idleOption.Checked = memory.SuggestWhenIdle; return; }
            memory.SuggestWhenIdle = enabled;
            if (!SaveProfile()) idleOption.Checked = memory.SuggestWhenIdle = !enabled;
        };
        idleOption.Disposed += (_, _) => idleTip.Dispose();
        return idleOption;
    }

    readonly CheckBox watchOption = new ThemedCheck { AutoSize = true };

    CheckBox BuildWatchOption()
    {
        watchOption.Text = FolderWatch.Option;
        watchOption.Checked = memory.WatchFolders;
        watchOption.CheckedChanged += (_, _) =>
        {
            bool on = watchOption.Checked;
            if (on == memory.WatchFolders) return;
            if (Locked || !memory.CanProcess) { watchOption.Checked = memory.WatchFolders; return; }
            // Only the background copy watches, so there has to be one.
            if (on && !background.Checked) background.Checked = true;
            if (on && !background.Checked) { watchOption.Checked = false; return; }
            memory.WatchFolders = on;
            if (!SaveProfile()) watchOption.Checked = memory.WatchFolders = !on;
        };
        return watchOption;
    }

    Control BuildIdleStrip()
    {
        idleStrip.Visible = false;
        idleStrip.Controls.Add(idleMessage);
        idleStrip.Controls.Add(reviewIdle = Btn(L.T("İncele"), () => _ = CheckIdleAsync(review: true)));
        idleStrip.Controls.Add(laterIdle = Btn(L.T("Ertele"), () => { idle.Reset(postpone: true); UpdateIdleStrip(); }));
        idleStrip.Controls.Add(stopIdle = Btn(L.T("Durdur"), idle.Cancel, idleOnly: false));
        return idleStrip;
    }

    void UpdateIdleStrip()
    {
        idleOption.Enabled = watchOption.Enabled = background.Enabled = memory.CanProcess && !Locked;
        string hint = idle.SignalMissing ? IdleSavings.NoSignal : IdleSavings.Hint;
        idleTip.SetToolTip(idleOption, hint);
        idleOption.AccessibleDescription = hint;
        idleMessage.Text = idle.Checking ? IdleSavings.Scanning : idle.Notice;
        reviewIdle.Visible = laterIdle.Visible = !idle.Checking;
        stopIdle.Visible = idle.Checking;
        idleStrip.Visible = memory.CanProcess && memory.Suggests &&
            (idle.Checking || !busy && idle.Offers.Count > 0);
    }

    async Task CheckIdleAsync(bool review = false)
    {
        bool Free() => idleReady && !IsDisposed && Visible && Enabled && !busy && !closeWhenDone;
        bool missing = idle.SignalMissing;
        bool completed = await idle.CheckAsync(memory, Free, on =>
        {
            measuring = on;
            progressText.Text = on ? IdleSavings.Scanning : L.T("Hazır");
            SetBusy(on);
        }, review);
        if (IsDisposed || !idleReady) return;
        if (completed || missing != idle.SignalMissing || !memory.CanProcess) ShowProtectionState();
        if (closeWhenDone && !busy) { Close(); return; }
        if (!review || !completed || !Free()) return;
        if (idle.Offers.Count == 0) { Tell(IdleOffer.Changed); return; }
        var approved = new List<IdleOffer>();
        using var dialog = IdleDialog(idle.Offers, approved);
        if (dialog.ShowDialog(this) != DialogResult.OK || approved.Count == 0) return;
        idle.Reset();
        tabs.SelectedIndex = 0;
        await RunCore("compress", approved.Select(a => a.Path).ToArray(), approved);
    }

    Form IdleDialog(IReadOnlyList<IdleOffer> offers, List<IdleOffer> approved)
    {
        var box = new Form
        {
            Text = IdleSavings.Title, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            Font = Font, BackColor = Theme.Canvas, ForeColor = Theme.Ink, Icon = Icon,
            ClientSize = new Size(Math.Min(ClientSize.Width, LogicalToDeviceUnits(680)),
                Math.Min(ClientSize.Height, LogicalToDeviceUnits(Math.Min(470, 190 + offers.Count * 64)))),
            MinimumSize = LogicalToDeviceUnits(new Size(400, 245)), Padding = new Padding(12),
        };
        var layout = Grid(Auto, Fill, Auto);
        var note = new Words { Text = IdleSavings.Explanation, Margin = new Padding(0, 0, 0, 10) };
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Surface };
        var list = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var actions = Bar();
        actions.Margin = new Padding(0, 10, 0, 0);
        var choices = new List<(CheckBox Box, IdleOffer Offer)>();
        var accept = Btn(L.T("Yeniden sıkıştır"), () =>
        {
            approved.AddRange(choices.Where(c => c.Box.Checked).Select(c => c.Offer));
            if (approved.Count > 0) box.DialogResult = DialogResult.OK;
        }, idleOnly: false, primary: true);
        accept.Enabled = false;
        var cancel = Btn(L.T("Vazgeç"), () => box.DialogResult = DialogResult.Cancel, idleOnly: false);
        box.CancelButton = cancel;
        actions.Controls.Add(accept);
        actions.Controls.Add(cancel);
        foreach (var offer in offers)
        {
            var check = new ThemedCheck
            {
                AutoSize = true, UseMnemonic = false, Margin = new Padding(4, 6, 4, 8),
                Text = offer.DisplayPath + Environment.NewLine + offer.Reason,
                AccessibleName = offer.DisplayPath, AccessibleDescription = offer.Reason,
            };
            check.CheckedChanged += (_, _) => accept.Enabled = choices.Any(c => c.Box.Checked);
            choices.Add((check, offer));
            list.Controls.Add(check);
        }
        scroll.Controls.Add(list);
        layout.Controls.Add(note, 0, 0);
        layout.Controls.Add(scroll, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        box.Controls.Add(layout);
        void Fit()
        {
            note.MaximumSize = new Size(Math.Max(180, layout.ClientSize.Width - 6), 0);
            var size = new Size(Math.Max(180, scroll.ClientSize.Width - LogicalToDeviceUnits(50)), 0);
            foreach (var (check, _) in choices) check.MaximumSize = size;
        }
        box.SizeChanged += (_, _) => Fit();
        box.Load += (_, _) => { Theme.Apply(box); Fit(); };
        return box;
    }
}
