using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Automation;

namespace RomRedux;

sealed class SavingsChart : Control
{
    internal Savings Data { get; } = new();
    public event Action? Changed;

    public SavingsChart()
    {
        Focusable = true;
        Height = 115;
        Margin = new Thickness(0, 0, 0, 5);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        LostFocus += (_, _) => { if (Data.Select(-1)) RefreshCaption(); };
    }

    internal void RefreshCaption()
    {
        AutomationProperties.SetName(this, Data.Caption);
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        e.Handled = true;
        if (e.Key == Key.Home ? Data.Select(0) : e.Key == Key.End ? Data.Select(Data.Points.Length - 1)
            : Data.Move(e.Key == Key.Left ? -1 : 1)) RefreshCaption();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Data.Select(Data.Hit(e.GetPosition(this).X, Bounds.Width))) RefreshCaption();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (Data.Select(-1)) RefreshCaption();
    }

    public override void Render(DrawingContext g)
    {
        base.Render(g);
        double width = Bounds.Width, height = Bounds.Height;
        g.DrawRectangle(Look.Soft, null, new Rect(Bounds.Size), 8, 8);
        if (Data.Points.Length == 0 || width < 220 || height < 50) return;
        double X(int i) => Data.X(i, width);
        double Y(long v) => Data.Y(v, height);
        void Label(string caption, double x, double y, double align)
        {
            var text = new FormattedText(caption, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, 12, Look.Gray);
            g.DrawText(text, new Point(x - text.Width * align, y - text.Height / 2));
        }
        var rule = new Pen(Look.Line);
        var zero = new Pen(Look.Gray);
        double left = Savings.Left, right = width - Savings.Right, floor = Y(0);
        foreach (long level in Data.Axis)
        {
            g.DrawLine(rule, new Point(left, Y(level)), new Point(right, Y(level)));
        }
        g.DrawLine(zero, new Point(left, floor), new Point(right, floor));
        double bar = Data.BarWidth(width);
        Point[] positions = Enumerable.Range(0, Data.Points.Length).Select(i => new Point(X(i), Y(Data.Value(i)))).ToArray();
        if (Data.Bars)
        {
            for (int i = 0; i < positions.Length; i++)
            {
                var point = positions[i];
                if (Data.Value(i) != 0) g.DrawRectangle(Data.Value(i) > 0 ? Look.Accent : Look.Gray, null,
                    new Rect(point.X - bar/2, Math.Min(point.Y, floor), bar, Math.Max(1, Math.Abs(point.Y - floor))), 2, 2);
            }
        }
        else
        {
            if (positions.Length > 1)
            {
                var polygon = new StreamGeometry();
                using (var context = polygon.Open())
                {
                    context.BeginFigure(new Point(positions[0].X, floor), true);
                    foreach (var point in positions) context.LineTo(point);
                    context.LineTo(new Point(positions[^1].X, floor));
                    context.EndFigure(true);
                }
                g.DrawGeometry(new SolidColorBrush(Look.Accent.Color, .14), null, polygon);
                var line = new Pen(Look.Accent, 2.2);
                for (int i = 1; i < positions.Length; ++i) g.DrawLine(line, positions[i-1], positions[i]);
            }
            for (int i = 0; i < positions.Length; ++i)
            {
                if (positions.Length > 18 && i != positions.Length - 1) continue;
                double r = i == positions.Length - 1 ? 3.8 : 2.4;
                g.DrawEllipse(Look.Accent, null, positions[i], r, r);
            }
        }
        if (Data.Focus >= 0)
        {
            var point = positions[Data.Focus];
            g.DrawLine(zero, new Point(point.X, Y(Data.High)), new Point(point.X, Y(Data.Low)));
            g.DrawEllipse(Look.Accent, null, point, 5, 5);
        }
        // Inside the plot, above their own line and over the drawing, so the chart keeps its whole width.
        foreach (long level in Data.Axis)
        {
            if (level == 0) continue;
            var text = new FormattedText(Fmt.Bytes(level), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Look.Gray);
            g.FillRectangle(Look.Soft, new Rect(left, Y(level) - text.Height - 2, text.Width + 4, text.Height));
            g.DrawText(text, new Point(left, Y(level) - text.Height - 2));
        }
        double date = new FormattedText(Savings.Day(Data.Points[0].From), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Typeface.Default, 12, Look.Gray).Width;
        if (Data.DateEach(width, date))
            for (int i = 0; i < positions.Length; i++) Label(Savings.Day(Data.Points[i].From), positions[i].X, height-13, .5);
        else if (Data.Points.Length == 1) Label(Savings.Day(Data.Points[0].From), (left+right)/2, height-13, .5);
        else
        {
            Label(Savings.Day(Data.Points[0].From), left, height-13, 0);
            Label(Savings.Day(Data.Points[^1].Through), right, height-13, 1);
        }
    }
}
