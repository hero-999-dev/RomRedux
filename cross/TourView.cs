using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace RomRedux;

/// <summary>
/// Lies over the whole window: everything is dimmed except the part a step is about, and a card beside it explains that part.
/// Nothing below takes a click while it is open.
/// </summary>
sealed class TourView : Panel
{
    static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(150, 8, 14, 26));
    readonly Tour.Step[] steps = Tour.Steps();
    readonly Action<Tour.Step> open;
    readonly Func<Tour.Spot, Control?> find;
    readonly Action done;
    readonly Veil veil = new() { IsHitTestVisible = false };
    readonly Border card;
    readonly TextBlock count = new() { Foreground = Look.Gray, FontSize = 12 };
    readonly SelectableTextBlock title = new() { FontWeight = FontWeight.Bold, FontSize = 18, TextWrapping = TextWrapping.Wrap, Foreground = Look.BarText };
    readonly SelectableTextBlock text = new() { TextWrapping = TextWrapping.Wrap, Foreground = Look.BarText };
    readonly ProgressBar bar = new() { Height = 4, MinHeight = 4, Foreground = Look.Accent };
    readonly Button skip, back, next;
    readonly DispatcherTimer glide = new() { Interval = TimeSpan.FromMilliseconds(15) };
    Rect from, to, hole;
    long began;
    int step;
    bool finished, moving;

    public TourView(Action<Tour.Step> open, Func<Tour.Spot, Control?> find, Action done)
    {
        (this.open, this.find, this.done) = (open, find, done);
        Background = Brushes.Transparent;
        Focusable = true;
        Button Make(string label, Action click, bool primary = false)
        {
            var b = new Button { Content = label, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 5) };
            if (primary) { b.Classes.Add("accent"); b.FontWeight = FontWeight.Bold; }
            else { b.Background = Look.Surface; b.Foreground = Look.BarText; b.BorderBrush = Look.Line; b.BorderThickness = new Thickness(1); }
            b.Click += (_, _) => click();
            return b;
        }
        skip = Make(Tour.Skip, Finish);
        back = Make(Tour.Back, () => Go(step - 1));
        next = Make(Tour.Next, () => Go(step + 1), primary: true);
        var moves = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { back, next } };
        var line = new Panel { Children = { skip, moves } };
        bar.Maximum = steps.Length;
        card = new Border
        {
            Width = 400, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = Look.Surface, BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 14),
            Child = new StackPanel { Spacing = 8, Children = { bar, count, title, text, line } },
        };
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        Children.Add(veil);
        Children.Add(card);
        glide.Tick += (_, _) => Glide();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // The window below has settled by now: a tab was opened, or the window was resized.
        LayoutUpdated += (_, _) => FindPart();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Go(0);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        glide.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    void Go(int index)
    {
        if (index < 0) return;
        if (index >= steps.Length) { Finish(); return; }
        step = index;
        Tour.Step now = steps[index];
        open(now);
        count.Text = $"{index + 1} / {steps.Length}";
        bar.Value = index + 1;
        title.Text = now.Title;
        text.Text = now.Text;
        Avalonia.Automation.AutomationProperties.SetName(card, now.Title + ". " + now.Text);
        back.IsVisible = index > 0;
        skip.IsVisible = index < steps.Length - 1;
        next.Content = index == steps.Length - 1 ? Tour.Done : Tour.Next;
        moving = true;
        InvalidateArrange();
        Dispatcher.UIThread.Post(() => next.Focus(), DispatcherPriority.Loaded);
    }

    /// <summary>Finds the part this step is about and moves the light and the card to it.</summary>
    void FindPart()
    {
        if (finished || Bounds.Width < 1) return;
        Rect goal = default;
        if (find(steps[step].Spot) is { } part && part.IsEffectivelyVisible && part.TranslatePoint(default, this) is { } at)
            goal = new Rect(at, part.Bounds.Size).Inflate(6).Intersect(new Rect(Bounds.Size).Deflate(2));
        Place(goal);
        if (goal == to && !moving) return;
        from = hole.Width > 0 ? hole : new Rect(goal.Center, default(Size));
        to = goal;
        if (moving && goal.Width > 0) { began = Environment.TickCount64; glide.Start(); }
        else { glide.Stop(); hole = goal; }
        moving = false;
        Draw();
    }

    /// <summary>Below the part, or above it, or in its lower right corner when it fills most of the window: the first buttons stay in sight.</summary>
    void Place(Rect goal)
    {
        const double gap = 14;
        Size size = card.DesiredSize;
        double x = (Bounds.Width - size.Width) / 2, y = (Bounds.Height - size.Height) / 2;
        if (goal.Width > 0)
        {
            x = goal.X + (goal.Width - size.Width) / 2;
            y = goal.Bottom + gap + size.Height <= Bounds.Height ? goal.Bottom + gap
                : goal.Y - gap - size.Height >= 0 ? goal.Y - gap - size.Height
                : goal.Bottom - 2 * gap - size.Height;
            if (y == goal.Bottom - 2 * gap - size.Height) x = goal.Right - 2 * gap - size.Width;
        }
        var margin = new Thickness(Math.Round(Math.Clamp(x, gap, Math.Max(gap, Bounds.Width - size.Width - gap))),
            Math.Round(Math.Clamp(y, gap, Math.Max(gap, Bounds.Height - size.Height - gap))), 0, 0);
        // DesiredSize includes the margin, so the card is placed by a transform, which leaves its size alone.
        var place = new TranslateTransform(margin.Left, margin.Top);
        if (card.RenderTransform is not TranslateTransform old || old.X != place.X || old.Y != place.Y) card.RenderTransform = place;
    }

    void Glide()
    {
        double part = Math.Min(1, (Environment.TickCount64 - began) / 240.0), ease = 1 - Math.Pow(1 - part, 3);
        double Mix(double a, double b) => a + (b - a) * ease;
        hole = new Rect(Mix(from.X, to.X), Mix(from.Y, to.Y), Mix(from.Width, to.Width), Mix(from.Height, to.Height));
        if (part >= 1) { hole = to; glide.Stop(); }
        Draw();
    }

    /// <summary>The shade, its opening and the ring around it: a panel cannot draw by itself.</summary>
    sealed class Veil : Control
    {
        internal Rect Hole;

        public override void Render(DrawingContext context)
        {
            var all = new RectangleGeometry(new Rect(Bounds.Size));
            if (Hole.Width < 1 || Hole.Height < 1) { context.DrawGeometry(Shade, null, all); return; }
            context.DrawGeometry(Shade, null, new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(Hole, 8, 8)));
            context.DrawRectangle(null, new Pen(Look.Accent, 2), Hole, 8, 8);
        }
    }

    void Draw()
    {
        veil.Hole = hole;
        veil.InvalidateVisual();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Finish(); break;
            case Key.Right or Key.PageDown: if (step < steps.Length - 1) Go(step + 1); break;
            case Key.Left or Key.PageUp: Go(step - 1); break;
            default: return;
        }
        e.Handled = true;
    }

    void Finish()
    {
        if (finished) return;
        finished = true;
        glide.Stop();
        done();
    }
}
