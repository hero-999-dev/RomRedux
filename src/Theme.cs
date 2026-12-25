namespace RomRedux;

/// <summary>
/// Light or dark: the memory's Theme ("" follows the system, "light", "dark"), set before a window is built.
/// The colours the window picks itself come from here, so they stay readable on both backgrounds.
/// </summary>
static class Theme
{
    public static readonly (string Code, string Name)[] Choices = [("", L.N("Sistem")), ("light", L.N("Açık")), ("dark", L.N("Koyu"))];

#pragma warning disable WFO5001 // the colour mode is still marked experimental in WinForms
    public static void Use(string code) => Application.SetColorMode(code switch
    {
        "dark" => SystemColorMode.Dark,
        "light" => SystemColorMode.Classic,
        _ => SystemColorMode.System,
    });

    public static bool Dark => Application.IsDarkModeEnabled;
#pragma warning restore WFO5001

    static Color Tone(int light, int dark) => Color.FromArgb(unchecked((int)0xff000000) | (Dark ? dark : light));
    public static Color Canvas => SystemInformation.HighContrast ? SystemColors.Control : Tone(0xf1f5fb, 0x111722);
    public static Color Surface => SystemInformation.HighContrast ? SystemColors.Window : Tone(0xffffff, 0x1b2432);
    public static Color Soft => SystemInformation.HighContrast ? SystemColors.Window : Tone(0xeef5ff, 0x212f44);
    public static Color Ink => SystemInformation.HighContrast ? SystemColors.WindowText : Tone(0x192d48, 0xecf3ff);
    public static Color Line => SystemInformation.HighContrast ? SystemColors.WindowText : Tone(0xc8d7e9, 0x405169);
    public static Color Accent => SystemInformation.HighContrast ? SystemColors.Highlight : Tone(0x175ed0, 0x78b5ff);
    public static Color Warn => Dark ? Color.FromArgb(0xE8, 0xB0, 0x4A) : Color.FromArgb(0x8A, 0x5A, 0x00);
    public static Color Bad => Dark ? Color.FromArgb(0xFF, 0x80, 0x66) : Color.FromArgb(0xB0, 0x3A, 0x1E);
    public static Color Link => Accent;
    public static Color Muted => Dark ? Color.FromArgb(0xB5, 0xBC, 0xC6) : Color.FromArgb(0x54, 0x5D, 0x66);
    public static Color BarBack => Tone(0xdce6f3, 0x354459);
    public static Color BarText => Ink;

    /// <summary>
    /// What WinForms' dark mode leaves light: buttons drawn flat in dark grey, list headers and scroll bars given
    /// Windows' own dark look. Every control added later gets the same.
    /// </summary>
    public static void Apply(Control root)
    {
        if (SystemInformation.HighContrast) return;
        Style(root);
        root.ControlAdded += (_, e) => { if (e.Control != null) Apply(e.Control); };
        foreach (Control child in root.Controls) Apply(child);
    }

    static void Style(Control c)
    {
        switch (c)
        {
            case ComboBox combo:
                combo.BackColor = Surface;
                combo.ForeColor = Ink;
                if (combo.IsHandleCreated) Frame(combo); else combo.HandleCreated += (_, _) => Frame(combo);
                break;
            case ThemedButton { Primary: true } b:
                b.ApplyAccent();
                break;
            case ThemedButton b:
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Line;
                b.BackColor = Surface;
                b.ForeColor = Ink;
                break;
            case ListView list:
                list.BackColor = Surface;
                list.ForeColor = Ink;
                list.BorderStyle = BorderStyle.FixedSingle;
                list.OwnerDraw = true;
                list.DrawColumnHeader += DrawHead;
                list.DrawItem += (_, e) => e.DrawDefault = true;
                list.DrawSubItem += (_, e) => e.DrawDefault = true;
                if (c.IsHandleCreated) Frame(c); else c.HandleCreated += (_, _) => Frame(c);
                break;
            case Words.Lines:
                break; // coloured by the text it belongs to
            case TreeView or ListBox or TextBox:
                c.BackColor = Surface;
                c.ForeColor = Ink;
                if (c is TreeView tree) { tree.ShowLines = false; tree.FullRowSelect = true; tree.BorderStyle = BorderStyle.FixedSingle; }
                if (c is ListBox box) box.BorderStyle = BorderStyle.FixedSingle;
                if (c.IsHandleCreated) Frame(c); else c.HandleCreated += (_, _) => Frame(c);
                break;
        }
    }

    /// <summary>
    /// The other look for a window that is already open. Only the colours change: nothing is built or arranged again,
    /// so whatever the window is showing or doing goes on.
    /// </summary>
    public static void Change(Form window, string code)
    {
        Color[] before = Palette();
        Use(code);
        if (SystemInformation.HighContrast) return;
        var tones = new Dictionary<int, Color>();
        foreach (var (old, now) in before.Zip(Palette())) tones[old.ToArgb()] = now;
        if (window.IsHandleCreated)
        {
            int dark = Dark ? 1 : 0;
            _ = DwmSetWindowAttribute(window.Handle, 20, ref dark, sizeof(int)); // the title bar
        }
        Recolour(window, tones);
        // Contents, backgrounds, every part and their frames, in one go.
        if (window.IsHandleCreated) _ = RedrawWindow(window.Handle, 0, 0, 0x1 | 0x4 | 0x80 | 0x400);
    }

    static Color[] Palette() => [Canvas, Surface, Soft, Ink, Line, Accent, Warn, Bad, Muted, BarBack];

    // From the outside in: a part without a colour of its own already has the new one by the time it is reached.
    static void Recolour(Control c, Dictionary<int, Color> tones)
    {
        if (c is not ThemedButton { Primary: true })
        {
            if (tones.TryGetValue(c.BackColor.ToArgb(), out Color back)) c.BackColor = back;
            if (tones.TryGetValue(c.ForeColor.ToArgb(), out Color ink)) c.ForeColor = ink;
            if (c is ThemedButton button) button.FlatAppearance.BorderColor = Line;
        }
        if (c is ListView list)
            foreach (ListViewItem item in list.Items)
                foreach (ListViewItem.ListViewSubItem cell in item.SubItems)
                    if (tones.TryGetValue(cell.ForeColor.ToArgb(), out Color own)) cell.ForeColor = own;
        if (c is TreeView tree) Nodes(tree.Nodes);
        if (c.IsHandleCreated && c is not Form) Dress(c);
        foreach (Control child in c.Controls) Recolour(child, tones);

        void Nodes(TreeNodeCollection nodes)
        {
            foreach (TreeNode node in nodes)
            {
                if (tones.TryGetValue(node.ForeColor.ToArgb(), out Color own)) node.ForeColor = own;
                Nodes(node.Nodes);
            }
        }
    }

    static void DrawHead(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using (var fill = new SolidBrush(Soft)) e.Graphics.FillRectangle(fill, e.Bounds);
        using (var pen = new Pen(Line))
        {
            if (sender is ListView list && e.ColumnIndex < list.Columns.Count - 1)
                e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }
        if (e.Header == null) return;
        Rectangle text = Rectangle.Inflate(e.Bounds, -6, 0);
        TextFormatFlags align = e.Header.TextAlign switch
        {
            HorizontalAlignment.Right => TextFormatFlags.Right,
            HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
            _ => TextFormatFlags.Left,
        };
        TextRenderer.DrawText(e.Graphics, e.Header.Text, e.Font ?? Control.DefaultFont, text, BarText,
            align | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    static void Frame(Control c)
    {
        Dress(c);
        if (c is ListView { BorderStyle: BorderStyle.FixedSingle } or TreeView { BorderStyle: BorderStyle.FixedSingle } or ListBox { BorderStyle: BorderStyle.FixedSingle })
            new Edge().AssignHandle(c.Handle);
    }

    static void Dress(Control c)
    {
        _ = SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
        if (c is not ListView) return;
        IntPtr header = SendMessage(c.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); // LVM_GETHEADER
        if (header != IntPtr.Zero) _ = SetWindowTheme(header, Dark ? "DarkMode_ItemsView" : null, null);
    }

    /// <summary>Windows draws a one-pixel frame in black or grey; this draws it in the line colour of the rest.</summary>
    sealed class Edge : NativeWindow
    {
        const int NcPaint = 0x85, Print = 0x317;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != NcPaint && m.Msg != Print) return;
            IntPtr dc = m.Msg == Print ? m.WParam : GetWindowDC(m.HWnd);
            if (dc == IntPtr.Zero) return;
            try
            {
                if (!GetWindowRect(m.HWnd, out Bounds r)) return;
                using var g = Graphics.FromHdc(dc);
                using var pen = new Pen(Line);
                g.DrawRectangle(pen, 0, 0, r.Right - r.Left - 1, r.Bottom - r.Top - 1);
            }
            finally { if (m.Msg != Print) _ = ReleaseDC(m.HWnd, dc); }
        }

        struct Bounds { public int Left, Top, Right, Bottom; }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetWindowDC(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr hwnd, IntPtr area, IntPtr region, int flags);
}

// Keep native button semantics, shortcuts and high-contrast rendering.
sealed class ThemedButton : Button
{
    [System.ComponentModel.DefaultValue(false)]
    public bool Primary { get; init; }

    public ThemedButton()
    {
        if (SystemInformation.HighContrast) return;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 1;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    /// <summary>
    /// The height the drop-down lists have too. Windows' own answer changes with the theme, light or dark,
    /// and is never the one it gives a list.
    /// </summary>
    public override Size GetPreferredSize(Size proposed)
    {
        if (SystemInformation.HighContrast) return base.GetPreferredSize(proposed);
        int width = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine).Width + Padding.Horizontal + LogicalToDeviceUnits(10);
        return new Size(Math.Max(width, MinimumSize.Width), Math.Max(ThemedCombo.RowHeight(this) + ThemedCombo.Frame, MinimumSize.Height));
    }

    public void ApplyAccent()
    {
        if (SystemInformation.HighContrast) return;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 1;
        FlatAppearance.BorderColor = BackColor = Color.FromArgb(0x16, 0x60, 0xBA);
        FlatAppearance.MouseOverBackColor = Color.FromArgb(0x11, 0x51, 0xA1);
        FlatAppearance.MouseDownBackColor = Color.FromArgb(0x0B, 0x43, 0x83);
        ForeColor = Color.White;
        Padding = new Padding(14, 0, 14, 0);
    }

    bool hover, pressed;
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); pressed = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        if (Width < 4 || Height < 4) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color fill = !Enabled ? Theme.BarBack : Primary
            ? pressed ? FlatAppearance.MouseDownBackColor : hover ? FlatAppearance.MouseOverBackColor : BackColor
            : hover ? Theme.Soft : Theme.Surface;
        Color outline = !Enabled || Primary ? fill : hover ? Theme.Accent : Theme.Line;
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(outline);
        var radius = new Size(LogicalToDeviceUnits(6), LogicalToDeviceUnits(6));
        g.FillRoundedRectangle(brush, bounds, radius);
        g.DrawRoundedRectangle(pen, bounds, radius);
        Color ink = !Enabled ? Theme.Muted : Primary ? Color.White : Theme.Ink;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
        if (Focused && ShowFocusCues)
            FocusRing.Draw(g, Rectangle.Inflate(ClientRectangle, -3, -3), Primary ? ink : Theme.Accent, this);
    }
}

/// <summary>A drop-down list drawn like the buttons beside it. The list, keyboard and screen reader stay Windows' own.</summary>
sealed class ThemedCombo : ComboBox
{
    bool hover;

    public ThemedCombo()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        if (SystemInformation.HighContrast) return;
        DrawMode = DrawMode.OwnerDrawFixed;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FitRow();
    }

    /// <summary>What Windows adds around the row of a closed list, at every scale.</summary>
    public const int Frame = 6;
    public static int RowHeight(Control box) => box.Font.Height + box.LogicalToDeviceUnits(8);

    void FitRow()
    {
        if (DrawMode == DrawMode.OwnerDrawFixed) ItemHeight = RowHeight(this);
    }

    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitRow(); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); FitRow(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }

    const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        if (Width < 4 || Height < 4) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        bool live = Enabled && (hover || Focused);
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        var radius = new Size(LogicalToDeviceUnits(6), LogicalToDeviceUnits(6));
        using (var fill = new SolidBrush(!Enabled ? Theme.BarBack : hover ? Theme.Soft : Theme.Surface)) g.FillRoundedRectangle(fill, bounds, radius);
        using (var pen = new Pen(live ? Theme.Accent : Enabled ? Theme.Line : Theme.BarBack)) g.DrawRoundedRectangle(pen, bounds, radius);
        int arrow = LogicalToDeviceUnits(18), half = LogicalToDeviceUnits(4), x = Width - arrow / 2 - LogicalToDeviceUnits(3), y = Height / 2;
        using (var pen = new Pen(Theme.Muted, LogicalToDeviceUnits(1) * 1.4f))
            g.DrawLines(pen, [new Point(x - half, y - half / 2), new Point(x, y + half / 2), new Point(x + half, y - half / 2)]);
        TextRenderer.DrawText(g, SelectedItem == null ? "" : GetItemText(SelectedItem), Font,
            new Rectangle(LogicalToDeviceUnits(4), 0, Width - arrow - LogicalToDeviceUnits(4), Height), Enabled ? Theme.Ink : Theme.Muted, Flags);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool on = e.State.HasFlag(DrawItemState.Selected);
        using (var fill = new SolidBrush(on ? Theme.Soft : Theme.Surface)) e.Graphics.FillRectangle(fill, e.Bounds);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(2), 0), on ? Theme.Accent : Theme.Ink, Flags);
    }
}

/// <summary>A message or a yes/no question in the application's own font, colours and buttons.</summary>
sealed class ThemedMessage : Form
{
    public ThemedMessage(Form owner, string title, string text, bool question)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(owner.DeviceDpi, owner.DeviceDpi);
        Font = owner.Font;
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Surface;
        ForeColor = Theme.Ink;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AccessibleRole = AccessibleRole.Dialog;
        AccessibleDescription = text;
        KeyPreview = true;
        // As in Windows' own message box: Ctrl+C copies the text.
        KeyDown += (_, e) =>
        {
            if (!e.Control || e.KeyCode != Keys.C) return;
            try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.ExternalException) { }
        };

        int U(int units) => owner.LogicalToDeviceUnits(units);
        var layout = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(U(18), U(16), U(18), U(12)),
        };
        var words = new Words
        {
            Text = text, Margin = Padding.Empty, Font = Font,
            MinimumSize = new Size(U(260), 0), MaximumSize = new Size(U(480), 0),
        };
        // A long list of names scrolls, so the buttons never leave the screen.
        Size full = words.GetPreferredSize(Size.Empty);
        int most = Screen.FromControl(owner).WorkingArea.Height * 3 / 5;
        bool tall = full.Height > most;
        var room = new Panel
        {
            AutoScroll = tall, TabStop = tall, Margin = new Padding(0, 0, 0, U(14)),
            Size = new Size(full.Width + (tall ? SystemInformation.VerticalScrollBarWidth : 0), Math.Min(full.Height, most)),
        };
        room.Controls.Add(words);
        layout.Controls.Add(room, 0, 0);
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        Button Choice(string caption, DialogResult answer, bool primary)
        {
            var button = new ThemedButton
            {
                Text = caption, DialogResult = answer, Primary = primary, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(U(84), 0), Margin = new Padding(U(6), 0, 0, 0), Padding = new Padding(U(6), 0, U(6), 0),
            };
            buttons.Controls.Add(button);
            return button;
        }
        AcceptButton = question ? Choice(L.T("Evet"), DialogResult.Yes, true) : Choice(L.T("Kapat"), DialogResult.OK, true);
        CancelButton = question ? Choice(L.T("Hayır"), DialogResult.No, false) : AcceptButton;
        layout.Controls.Add(buttons, 0, 1);
        Controls.Add(layout);
        Theme.Apply(this);
    }
}

sealed class ThemedTabs : TabControl
{
    public ThemedTabs()
    {
        if (SystemInformation.HighContrast) return;
        Padding = new Point(14, 7);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        if (SelectedTab == null) { base.OnSelectedIndexChanged(e); return; }
        // The new page appears in one go, not part by part.
        bool hold = Visible && IsHandleCreated;
        if (hold) _ = SendMessage(Handle, 0x0B, 0, 0); // WM_SETREDRAW
        try { Open(SelectedTab, () => base.OnSelectedIndexChanged(e)); }
        finally
        {
            if (hold)
            {
                _ = SendMessage(Handle, 0x0B, 1, 0);
                _ = RedrawWindow(Handle, 0, 0, 0x1 | 0x4 | 0x80 | 0x400); // invalidate, erase, all children, frames
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint SendMessage(nint hwnd, int msg, nint w, nint l);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RedrawWindow(nint hwnd, nint area, nint region, int flags);

    // What a page looked like when its parts were last put in place. Changes to a hidden page still arrange it at once,
    // so coming back to one of the same size needs no new arrangement.
    readonly Dictionary<TabPage, (Size Size, Font Font)> arranged = [];

    void Open(TabPage page, Action show)
    {
        bool same = false;
        Once(page, () =>
        {
            show();
            same = arranged.TryGetValue(page, out var last) && last == (page.Size, page.Font);
        }, () => !same);
        arranged[page] = (page.Size, page.Font);
    }

    /// <summary>Makes a page's windows and puts its parts in place before it is opened, so its first opening is as quick as the next.</summary>
    public void Prepare(TabPage page)
    {
        if (!IsHandleCreated || arranged.ContainsKey(page)) return;
        if (page == SelectedTab) { arranged[page] = (page.Size, page.Font); return; }
        static void Make(Control part)
        {
            _ = part.Handle;
            foreach (Control child in part.Controls) Make(child);
        }
        Open(page, () =>
        {
            page.Bounds = DisplayRectangle;
            Make(page);
        });
    }

    /// <summary>
    /// Every part that appears makes the parts around it lay themselves out again. Here they do it once, at the end:
    /// the outermost first, as that arranges the parts inside it as well. The ones it did not reach follow.
    /// </summary>
    internal static void Once(Control root, Action show, Func<bool>? again = null)
    {
        var parts = new List<Control>();
        void Hold(Control part)
        {
            part.SuspendLayout();
            parts.Add(part);
            foreach (Control child in part.Controls) if (child.HasChildren) Hold(child);
        }
        Hold(root);
        // A page behind the open one is arranged when it is made ready or opened.
        static bool Behind(Control? part)
        {
            for (; part != null; part = part.Parent) if (part is TabPage { Parent: TabControl tabs } page && tabs.SelectedTab != page) return true;
            return false;
        }
        try { show(); }
        finally
        {
            var arranged = new HashSet<Control>();
            void Note(object? part, LayoutEventArgs e) => arranged.Add((Control)part!);
            foreach (Control part in parts) { part.ResumeLayout(false); part.Layout += Note; }
            foreach (Control part in parts)
                if (!arranged.Contains(part) && (again?.Invoke() ?? true) && !(root is Form && Behind(part))) part.PerformLayout();
            foreach (Control part in parts) part.Layout -= Note;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        // Only the row of tabs needs a buffer against flicker. The page covers nearly all the rest,
        // so no picture as large as the window is made at every change of tab.
        Rectangle page = DisplayRectangle;
        var row = new Rectangle(0, 0, Width, page.Top);
        if (row.Width > 0 && row.Height > 0 && e.ClipRectangle.IntersectsWith(row))
        {
            using var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, row);
            Draw(buffer.Graphics);
            buffer.Render();
        }
        e.Graphics.ExcludeClip(row);
        if (TabCount > 0) e.Graphics.ExcludeClip(page);
        e.Graphics.Clear(Theme.Canvas);
        if (TabCount == 0) return;
        using var edge = new SolidBrush(Theme.Surface);
        e.Graphics.FillRectangle(edge, Rectangle.Inflate(page, 3, 3));
    }

    void Draw(Graphics g)
    {
        g.Clear(Theme.Canvas);
        using var sheet = new SolidBrush(Theme.Surface);
        using var accent = new SolidBrush(Theme.Accent);
        using var bold = new Font(Font, FontStyle.Bold);
        if (TabCount > 0) g.FillRectangle(sheet, Rectangle.Inflate(DisplayRectangle, 3, 3));
        for (int i = 0; i < TabCount; i++)
        {
            Rectangle rect = GetTabRect(i);
            bool on = i == SelectedIndex;
            if (on)
            {
                g.FillRectangle(sheet, rect);
                int marker = LogicalToDeviceUnits(3);
                g.FillRectangle(accent, rect.X + 8, rect.Bottom - marker, rect.Width - 16, marker);
            }
            TextRenderer.DrawText(g, TabPages[i].Text, on ? bold : Font, rect, on ? Theme.Accent : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (on && Focused && ShowFocusCues)
                FocusRing.Draw(g, new Rectangle(rect.X + 3, rect.Y + 3, rect.Width - 6, rect.Height - 6 - LogicalToDeviceUnits(4)), Theme.Accent, this);
        }
    }
}
