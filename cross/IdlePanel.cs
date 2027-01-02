using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Automation;

namespace RomRedux;

sealed partial class MainWindow
{
    readonly IdleSavings idle = new();
    readonly CheckBox idleOption = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly WrapPanel idleStrip = Bar();
    readonly TextBlock idleMessage = new() { Margin = new Thickness(0, 5, 10, 4), TextWrapping = TextWrapping.Wrap };
    Button reviewIdle = null!, laterIdle = null!, stopIdle = null!;
    bool idleReady;

    CheckBox BuildIdleOption()
    {
        idleOption.Content = IdleSavings.Option;
        idleOption.IsChecked = memory.SuggestWhenIdle;
        idleOption.IsCheckedChanged += (_, _) =>
        {
            bool enabled = idleOption.IsChecked == true;
            if (enabled == memory.SuggestWhenIdle) return;
            if (Locked || !memory.CanProcess) { idleOption.IsChecked = memory.SuggestWhenIdle; return; }
            memory.SuggestWhenIdle = enabled;
            if (!SaveProfile()) idleOption.IsChecked = memory.SuggestWhenIdle = !enabled;
        };
        return idleOption;
    }

    Control BuildIdleStrip()
    {
        idleStrip.IsVisible = false;
        idleStrip.Children.Add(idleMessage);
        idleStrip.Children.Add(reviewIdle = Btn(L.T("İncele"), () => _ = CheckIdleAsync(review: true)));
        idleStrip.Children.Add(laterIdle = Btn(L.T("Ertele"), () => { PostponeIdle(); UpdateIdleStrip(); }));
        idleStrip.Children.Add(stopIdle = Btn(L.T("Durdur"), idle.Cancel, idleOnly: false));
        return idleStrip;
    }

    /// <summary>The offers of this window, or else the ones found while no window was open.</summary>
    IReadOnlyList<IdleOffer> Waiting => idle.Offers.Count > 0 ? idle.Offers : WaitingOffers.Read(memory);

    void PostponeIdle()
    {
        idle.Reset(postpone: true);
        WaitingOffers.Postpone(memory);
    }

    void UpdateIdleStrip()
    {
        var waiting = idle.Checking || busy ? [] : Waiting;
        idleOption.IsEnabled = background.IsEnabled = memory.CanProcess && !Locked;
        string hint = idle.SignalMissing ? IdleSavings.NoSignal : IdleSavings.Hint;
        ToolTip.SetTip(idleOption, hint);
        AutomationProperties.SetHelpText(idleOption, hint);
        idleMessage.Text = idle.Checking ? IdleSavings.Scanning : IdleSavings.NoticeOf(waiting);
        reviewIdle.IsVisible = laterIdle.IsVisible = !idle.Checking;
        stopIdle.IsVisible = idle.Checking;
        idleStrip.IsVisible = memory.CanProcess && memory.SuggestWhenIdle &&
            (idle.Checking || waiting.Count > 0);
    }

    async Task CheckIdleAsync(bool review = false)
    {
        bool Free() => idleReady && IsVisible && IsEnabled && !busy && !asking && !closeWhenDone && !OwnedWindows.Any(w => w.IsVisible);
        bool missing = idle.SignalMissing;
        if (review) idle.Take(WaitingOffers.Read(memory));
        bool completed = await idle.CheckAsync(memory, Free, on =>
        {
            measuring = on;
            progressText.Text = on ? IdleSavings.Scanning : L.T("Hazır");
            SetBusy(on);
        }, review);
        if (!idleReady) return;
        if (completed) WaitingOffers.Keep(memory, idle.Offers, null, idle.Unknown);
        if (completed || missing != idle.SignalMissing || !memory.CanProcess) ShowProtectionState();
        if (closeWhenDone && !busy) { Close(); return; }
        if (!review || !completed || !Free()) return;
        if (idle.Offers.Count == 0) { await Tell(IdleOffer.Changed); return; }
        var approved = await IdleDialog(idle.Offers, ClientSize.Width).ShowDialog<List<IdleOffer>?>(this);
        if (approved is not { Count: > 0 } || !idleReady) return;
        idle.Reset();
        tabs.SelectedIndex = 0;
        await RunCore("compress", approved.Select(a => a.Path).ToArray(), approved);
    }

    internal static Window IdleDialog(IReadOnlyList<IdleOffer> offers, double ownerWidth) =>
        ChooseDialog(IdleSavings.Title, [.. offers.Select(o => (o, o.DisplayPath, o.Reason, false))], ownerWidth);

    static Window ChooseDialog<T>(string title, IReadOnlyList<(T Item, string Path, string Reason, bool Ticked)> offers, double ownerWidth, bool all = false)
    {
        var box = new Window
        {
            Title = title, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp(ownerWidth, 400, 680), Height = Math.Min(470, 220 + offers.Count * 68),
            MinWidth = 400, MinHeight = 245, Background = Look.Surface,
        };
        var choices = new List<(CheckBox Box, T Item)>();
        var accept = StyledButton(L.T("Yeniden sıkıştır"), () =>
        {
            var approved = choices.Where(c => c.Box.IsChecked == true).Select(c => c.Item).ToList();
            if (approved.Count > 0) box.Close(approved);
        }, primary: true);
        accept.IsEnabled = false;
        var cancel = StyledButton(L.T("Vazgeç"), () => box.Close());
        cancel.IsCancel = true;
        var actions = Bar();
        actions.Margin = new Thickness(0, 12, 0, 0);
        actions.Children.Add(accept);
        actions.Children.Add(cancel);
        if (all) actions.Children.Add(StyledButton(L.T("Tümü"), () =>
        {
            bool on = choices.Any(c => c.Box.IsChecked != true);
            foreach (var (one, _) in choices) one.IsChecked = on;
        }));
        var list = new StackPanel { Spacing = 8 };
        foreach (var (item, path, reason, ticked) in offers)
        {
            var label = new StackPanel { Spacing = 2 };
            label.Children.Add(new TextBlock { Text = path, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            label.Children.Add(new TextBlock { Text = reason, Foreground = Look.Gray, TextWrapping = TextWrapping.Wrap });
            var check = new CheckBox { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(check, path);
            AutomationProperties.SetHelpText(check, reason);
            check.IsCheckedChanged += (_, _) => accept.IsEnabled = choices.Any(c => c.Box.IsChecked == true);
            choices.Add((check, item));
            check.IsChecked = ticked;
            list.Children.Add(check);
        }
        var scroll = new ScrollViewer
        {
            Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var layout = Grid("Auto,*,Auto", Text(IdleSavings.Explanation, 14), scroll, actions);
        layout.Margin = new Thickness(16);
        box.Content = layout;
        return box;
    }
}
