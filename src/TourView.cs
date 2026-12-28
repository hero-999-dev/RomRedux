using System.Drawing.Drawing2D;

namespace RomRedux;

/// <summary>
/// Lies over the whole window: everything is dimmed except the part a step is about, and a card beside it explains that part.
/// The window below is shown as a picture of itself, so nothing in it can be pressed by accident.
/// </summary>
sealed class TourView : ContainerControl
{
    readonly Control root;
    readonly Tour.Step[] steps = Tour.Steps();
    readonly Action<Tour.Step> open;
    readonly Func<Tour.Spot, Control?> find;
    readonly Action done;
    readonly TableLayoutPanel card;
    readonly Label count = new() { AutoSize = true, UseMnemonic = false, Margin = Padding.Empty };
    readonly Words title, text;
    readonly ThemedButton skip, back, next;
    readonly System.Windows.Forms.Timer glide = new() { Interval = 15 }, settle = new() { Interval = 60 };
    Bitmap? bright, dim;
    RectangleF from, to, hole;
    long began;
    int step;

    public TourView(Control root, Font font, Action<Tour.Step> open, Func<Tour.Spot, Control?> find, Action done)
    {
        (this.root, this.open, this.find, this.done) = (root, open, find, done);
        Font = font;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        int U(int n) => root.LogicalToDeviceUnits(n);
        title = new Words { Font = new Font(font.FontFamily, font.Size + 4, FontStyle.Bold), Margin = new Padding(0, U(4), 0, U(6)) };
        text = new Words { Margin = new Padding(0, 0, 0, U(14)) };
        ThemedButton Button(string label, Action click, bool primary = false)
        {
            var b = new ThemedButton
            {
                Text = label, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Primary = primary,
                Padding = new Padding(U(6), 0, U(6), 0), Margin = new Padding(U(6), 0, 0, 0), UseVisualStyleBackColor = true,
            };
            if (primary) { b.Font = new Font(font, FontStyle.Bold); b.ApplyAccent(); }
            b.Click += (_, _) => click();
            return b;
        }
        next = Button(Tour.Next, () => Go(step + 1), primary: true);
        back = Button(Tour.Back, () => Go(step - 1));
        skip = Button(Tour.Skip, Finish);
        skip.Margin = Padding.Empty;
        next.TabIndex = 0;
        var moves = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Right };
        moves.Controls.AddRange([back, next]);
        var bar = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(skip, 0, 0);
        bar.Controls.Add(moves, 1, 0);
        int width = U(400);
        card = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 4, BackColor = Theme.Surface, ForeColor = Theme.Ink,
            Padding = new Padding(U(18), U(18), U(18), U(16)), MinimumSize = new Size(width, 0), MaximumSize = new Size(width, 0),
            AccessibleRole = AccessibleRole.Dialog,
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width - card.Padding.Horizontal));
        title.MaximumSize = text.MaximumSize = new Size(width - card.Padding.Horizontal, 0);
        count.ForeColor = Theme.Muted;
        card.Controls.Add(count, 0, 0);
        card.Controls.Add(title, 0, 1);
        card.Controls.Add(text, 0, 2);
        card.Controls.Add(bar, 0, 3);
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            using var track = new SolidBrush(Theme.BarBack);
            using var bar = new SolidBrush(Theme.Accent);
            e.Graphics.FillRectangle(track, 0, 0, card.Width, U(4));
            e.Graphics.FillRectangle(bar, 0, 0, card.Width * (step + 1) / steps.Length, U(4));
        };
        Controls.Add(card);
        Theme.Apply(card);
        glide.Tick += (_, _) => Glide();
        settle.Tick += (_, _) => { settle.Stop(); Look(); };
        root.Layout += RootMoved;
    }

    void RootMoved(object? sender, LayoutEventArgs e) { settle.Stop(); settle.Start(); }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Go(0); }

    void Go(int index)
    {
        if (index < 0) return;
        if (index >= steps.Length) { Finish(); return; }
        step = index;
        Tour.Step now = steps[index];
        open(now);
        count.Text = $"{index + 1} / {steps.Length}";
        title.Text = now.Title;
        text.Text = now.Text;
        card.AccessibleName = now.Title + ". " + now.Text;
        back.Visible = index > 0;
        skip.Visible = index < steps.Length - 1;
        next.Text = index == steps.Length - 1 ? Tour.Done : Tour.Next;
        card.Invalidate();
        Look(moving: true);
        next.Focus();
    }

    /// <summary>Takes a new picture of the window and finds the part this step is about.</summary>
    void Look(bool moving = false)
    {
        if (IsDisposed || root.Width < 1 || root.Height < 1) return;
        root.Update();
        if (bright?.Size != root.Size)
        {
            bright?.Dispose();
            dim?.Dispose();
            bright = new Bitmap(root.Width, root.Height);
            dim = new Bitmap(root.Width, root.Height);
        }
        root.DrawToBitmap(bright, new Rectangle(Point.Empty, root.Size));
        using (Graphics g = Graphics.FromImage(dim!))
        {
            g.DrawImageUnscaled(bright, 0, 0);
            using var shade = new SolidBrush(Color.FromArgb(Theme.Dark ? 165 : 140, 8, 14, 26));
            g.FillRectangle(shade, 0, 0, dim!.Width, dim.Height);
        }
        RectangleF goal = RectangleF.Empty;
        if (find(steps[step].Spot) is { IsHandleCreated: true, Visible: true } part)
        {
            Rectangle at = root.RectangleToClient(part.RectangleToScreen(new Rectangle(Point.Empty, part.Size)));
            int air = LogicalToDeviceUnits(6);
            goal = Rectangle.Intersect(Rectangle.Inflate(at, air, air), Rectangle.Inflate(new Rectangle(Point.Empty, root.Size), -2, -2));
        }
        Place(goal);
        bool grow = hole.IsEmpty;
        from = grow ? Shrunk(goal) : hole;
        to = goal;
        if (moving && SystemInformation.UIEffectsEnabled && !goal.IsEmpty)
        {
            began = Environment.TickCount64;
            glide.Start();
        }
        else { glide.Stop(); hole = goal; }
        Invalidate();
    }

    static RectangleF Shrunk(RectangleF r) => new(r.X + r.Width / 2, r.Y + r.Height / 2, 0, 0);

    void Glide()
    {
        double part = Math.Min(1, (Environment.TickCount64 - began) / 240.0);
        float ease = (float)(1 - Math.Pow(1 - part, 3));
        hole = new RectangleF(from.X + (to.X - from.X) * ease, from.Y + (to.Y - from.Y) * ease,
            from.Width + (to.Width - from.Width) * ease, from.Height + (to.Height - from.Height) * ease);
        if (part >= 1) { hole = to; glide.Stop(); }
        Invalidate();
    }

    /// <summary>Below the part, or above it, or in its lower right corner when it fills most of the window: the first buttons stay in sight.</summary>
    void Place(RectangleF goal)
    {
        Size size = card.GetPreferredSize(Size.Empty);
        int gap = LogicalToDeviceUnits(14);
        int x = (Width - size.Width) / 2, y = (Height - size.Height) / 2;
        if (!goal.IsEmpty)
        {
            x = (int)(goal.X + (goal.Width - size.Width) / 2);
            y = goal.Bottom + gap + size.Height <= Height ? (int)goal.Bottom + gap
                : goal.Y - gap - size.Height >= 0 ? (int)goal.Y - gap - size.Height
                : (int)goal.Bottom - 2 * gap - size.Height;
            if (y == (int)goal.Bottom - 2 * gap - size.Height) x = (int)goal.Right - 2 * gap - size.Width;
        }
        card.Location = new Point(Math.Clamp(x, gap, Math.Max(gap, Width - size.Width - gap)), Math.Clamp(y, gap, Math.Max(gap, Height - size.Height - gap)));
    }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); settle.Stop(); settle.Start(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Canvas);
        if (dim == null || bright == null) return;
        g.DrawImageUnscaled(dim, 0, 0);
        if (hole.Width < 4 || hole.Height < 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using GraphicsPath shape = DiskPanel.Rounded(Rectangle.Round(hole), LogicalToDeviceUnits(8));
        var state = g.Save();
        g.SetClip(shape);
        g.DrawImageUnscaled(bright, 0, 0);
        g.Restore(state);
        using var ring = new Pen(Theme.Accent, LogicalToDeviceUnits(2));
        g.DrawPath(ring, shape);
    }

    // Tab stays inside the card; the arrows and Esc work wherever the focus is.
    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        switch (keys)
        {
            case Keys.Escape: Finish(); return true;
            case Keys.Right or Keys.PageDown: if (step < steps.Length - 1) Go(step + 1); return true;
            case Keys.Left or Keys.PageUp: Go(step - 1); return true;
            case Keys.Tab: SelectNextControl(ActiveControl, true, true, true, true); return true;
            case Keys.Tab | Keys.Shift: SelectNextControl(ActiveControl, false, true, true, true); return true;
            case Keys.Tab | Keys.Control or Keys.Tab | Keys.Control | Keys.Shift: return true;
        }
        return base.ProcessCmdKey(ref msg, keys);
    }

    bool finished;
    void Finish()
    {
        if (finished) return;
        finished = true;
        done();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            root.Layout -= RootMoved;
            glide.Dispose();
            settle.Dispose();
            bright?.Dispose();
            dim?.Dispose();
        }
        base.Dispose(disposing);
    }
}
