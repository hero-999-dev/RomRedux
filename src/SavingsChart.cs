using System.Drawing.Drawing2D;

namespace RomRedux;

sealed class SavingsChart : Control
{
    internal Savings Data { get; } = new();
    public event Action? Changed;

    public SavingsChart()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = true;
        Height = 115;
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
        AccessibleRole = AccessibleRole.Chart;
        Margin = new Padding(0, 0, 0, 5);
    }

    internal void RefreshCaption()
    {
        AccessibleName = Data.Caption;
        Invalidate();
        Changed?.Invoke();
    }

    protected override bool IsInputKey(Keys key) => (key & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is not (Keys.Left or Keys.Right or Keys.Home or Keys.End)) return;
        e.Handled = true;
        if (e.KeyCode == Keys.Home ? Data.Select(0) : e.KeyCode == Keys.End ? Data.Select(Data.Points.Length - 1)
            : Data.Move(e.KeyCode == Keys.Left ? -1 : 1)) RefreshCaption();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        double scale = DeviceDpi / 96d;
        if (Data.Select(Data.Hit(e.X / scale, ClientSize.Width / scale))) RefreshCaption();
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (Data.Select(-1)) RefreshCaption();
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Data.Select(-1); RefreshCaption(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(Theme.Soft);
        float s = DeviceDpi / 96f;
        double width = ClientSize.Width / s, height = ClientSize.Height / s;
        if (Focused && ShowFocusCues) FocusRing.Draw(g, Rectangle.Inflate(ClientRectangle, -2, -2), Theme.Accent, this);
        if (Data.Points.Length == 0 || width < 220 || height < 50) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float X(int i) => (float)Data.X(i, width) * s;
        float Y(long v) => (float)Data.Y(v, height) * s;
        using var rule = new Pen(Theme.Line, s);
        using var zero = new Pen(Theme.Muted, s);
        using var line = new Pen(Theme.Accent, 2.2f * s) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(34, Theme.Accent));
        using var up = new SolidBrush(Theme.Accent);
        using var down = new SolidBrush(Theme.Muted);
        using var dot = new SolidBrush(Theme.Accent);
        float left = (float)Savings.Left * s, right = ClientSize.Width - (float)Savings.Right * s;
        float floor = Y(0);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        foreach (long level in Data.Axis)
        {
            float y = Y(level);
            g.DrawLine(rule, left, y, right, y);
        }
        g.DrawLine(zero, left, floor, right, floor);
        float bar = (float)Data.BarWidth(width) * s;
        PointF[] positions = Enumerable.Range(0, Data.Points.Length).Select(i => new PointF(X(i), Y(Data.Value(i)))).ToArray();
        if (Data.Bars)
        {
            for (int i = 0; i < positions.Length; i++)
            {
                var point = positions[i];
                if (Data.Value(i) != 0) g.FillRectangle(Data.Value(i) > 0 ? up : down,
                    point.X - bar/2, Math.Min(point.Y, floor), bar, Math.Max(s, Math.Abs(point.Y - floor)));
            }
        }
        else
        {
            if (positions.Length > 1)
            {
                g.FillPolygon(fill, [new PointF(positions[0].X, floor), .. positions, new PointF(positions[^1].X, floor)]);
                g.DrawLines(line, positions);
            }
            for (int i = 0; i < positions.Length; ++i)
            {
                if (positions.Length > 18 && i != positions.Length - 1) continue;
                float r = i == positions.Length - 1 ? 3.8f*s : 2.4f*s;
                g.FillEllipse(dot, positions[i].X-r, positions[i].Y-r, r*2, r*2);
            }
        }
        if (Data.Focus >= 0)
        {
            PointF point = positions[Data.Focus];
            g.DrawLine(zero, point.X, Y(Data.High), point.X, Y(Data.Low));
            g.FillEllipse(dot, point.X-5*s, point.Y-5*s, 10*s, 10*s);
        }
        // Inside the plot, above their own line and over the drawing, so the chart keeps its whole width.
        foreach (long level in Data.Axis)
        {
            if (level == 0) continue;
            string text = Fmt.Bytes(level);
            var box = new Rectangle((int)left, (int)(Y(level) - 18*s), TextRenderer.MeasureText(g, text, Font, Size.Empty, flags).Width + (int)(4*s), (int)(16*s));
            TextRenderer.DrawText(g, text, Font, box, Theme.Muted, Theme.Soft, flags | TextFormatFlags.Left);
        }
        Rectangle axis = new((int)left, (int)(height*s - 23*s), (int)(right-left), (int)(21*s));
        int date = TextRenderer.MeasureText(g, Savings.Day(Data.Points[0].From), Font, Size.Empty, flags).Width;
        if (Data.DateEach(width, date / s))
            for (int i = 0; i < positions.Length; i++)
                TextRenderer.DrawText(g, Savings.Day(Data.Points[i].From), Font,
                    new Rectangle((int)(positions[i].X - date / 2f), axis.Top, date + 2, axis.Height), Theme.Muted, flags | TextFormatFlags.HorizontalCenter);
        else if (Data.Points.Length == 1)
            TextRenderer.DrawText(g, Savings.Day(Data.Points[0].From), Font, axis, Theme.Muted, flags | TextFormatFlags.HorizontalCenter);
        else
        {
            TextRenderer.DrawText(g, Savings.Day(Data.Points[0].From), Font, axis, Theme.Muted, flags | TextFormatFlags.Left);
            TextRenderer.DrawText(g, Savings.Day(Data.Points[^1].Through), Font, axis, Theme.Muted, flags | TextFormatFlags.Right);
        }
    }
}
