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
        idleStrip.Children.Add(laterIdle = Btn(L.T("Ertele"), () => { idle.Reset(postpone: true); UpdateIdleStrip(); }));
        idleStrip.Children.Add(stopIdle = Btn(L.T("Durdur"), idle.Cancel, idleOnly: false));
        return idleStrip;
    }

    void UpdateIdleStrip()
    {
        idleOption.IsEnabled = background.IsEnabled = memory.CanProcess && !Locked;
        string hint = idle.SignalMissing ? IdleSavings.NoSignal : IdleSavings.Hint;
        ToolTip.SetTip(idleOption, hint);
        AutomationProperties.SetHelpText(idleOption, hint);
        idleMessage.Text = idle.Checking ? IdleSavings.Scanning : idle.Notice;
        reviewIdle.IsVisible = laterIdle.IsVisible = !idle.Checking;
        stopIdle.IsVisible = idle.Checking;
        idleStrip.IsVisible = memory.CanProcess && memory.SuggestWhenIdle &&
            (idle.Checking || !busy && idle.Offers.Count > 0);
    }

    async Task CheckIdleAsync(bool review = false)
    {
        bool Free() => idleReady && IsVisible && IsEnabled && !busy && !asking && !closeWhenDone && !OwnedWindows.Any(w => w.IsVisible);
        bool missing = idle.SignalMissing;
        bool completed = await idle.CheckAsync(memory, Free, on =>
        {
            measuring = on;
            progressText.Text = on ? IdleSavings.Scanning : L.T("Hazır");
            SetBusy(on);
        }, review);
        if (!idleReady) return;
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

    internal static Window IdleDialog(IReadOnlyList<IdleOffer> offers, double ownerWidth)
    {
        var box = new Window
        {
            Title = IdleSavings.Title, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp(ownerWidth, 400, 680), Height = Math.Min(470, 220 + offers.Count * 68),
            MinWidth = 400, MinHeight = 245, Background = Look.Surface,
        };
        var choices = new List<(CheckBox Box, IdleOffer Offer)>();
        var accept = StyledButton(L.T("Yeniden sıkıştır"), () =>
        {
            var approved = choices.Where(c => c.Box.IsChecked == true).Select(c => c.Offer).ToList();
            if (approved.Count > 0) box.Close(approved);
        }, primary: true);
        accept.IsEnabled = false;
        var cancel = StyledButton(L.T("Vazgeç"), () => box.Close());
        cancel.IsCancel = true;
        var actions = Bar();
        actions.Margin = new Thickness(0, 12, 0, 0);
        actions.Children.Add(accept);
        actions.Children.Add(cancel);
        var list = new StackPanel { Spacing = 8 };
        foreach (var offer in offers)
        {
            var label = new StackPanel { Spacing = 2 };
            label.Children.Add(new TextBlock { Text = offer.DisplayPath, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            label.Children.Add(new TextBlock { Text = offer.Reason, Foreground = Look.Gray, TextWrapping = TextWrapping.Wrap });
            var check = new CheckBox { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(check, offer.DisplayPath);
            AutomationProperties.SetHelpText(check, offer.Reason);
            check.IsCheckedChanged += (_, _) => accept.IsEnabled = choices.Any(c => c.Box.IsChecked == true);
            choices.Add((check, offer));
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
