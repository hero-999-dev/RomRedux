namespace RomRedux;

/// <summary>
/// Light or dark: the memory's Theme ("" follows the system, "light", "dark"), set once before the first window.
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
    public static Color Gain => Dark ? Color.FromArgb(0x6B, 0xDD, 0xAC) : Color.FromArgb(0x00, 0x70, 0x4C);
    public static Color Muted => Dark ? Color.FromArgb(0xB5, 0xBC, 0xC6) : Color.FromArgb(0x54, 0x5D, 0x66);
    public static Color BarBack => Tone(0xdce6f3, 0x354459);
    public static Color BarText => Ink;

    static Color ButtonBack => Surface;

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
            case ComboBox combo when Dark:
                combo.FlatStyle = FlatStyle.Flat;
                combo.BackColor = ButtonBack;
                combo.ForeColor = BarText;
                combo.DrawMode = DrawMode.OwnerDrawFixed;
                combo.ItemHeight = combo.Font.Height + combo.LogicalToDeviceUnits(2);
                combo.DrawItem += DrawOption;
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
                if (Dark) { if (c.IsHandleCreated) DarkFrame(c); else c.HandleCreated += (_, _) => DarkFrame(c); }
                break;
            case TreeView or ListBox or TextBox:
                c.BackColor = Surface;
                c.ForeColor = Ink;
                if (Dark) { if (c.IsHandleCreated) DarkFrame(c); else c.HandleCreated += (_, _) => DarkFrame(c); }
                break;
        }
    }

    static void DrawOption(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox box || e.Index < 0) return;
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        using var fill = new SolidBrush(selected ? SystemColors.Highlight : ButtonBack);
        e.Graphics.FillRectangle(fill, e.Bounds);
        TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), box.Font, e.Bounds,
            !box.Enabled ? Muted : selected ? SystemColors.HighlightText : BarText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        e.DrawFocusRectangle();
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

    static void DarkFrame(Control c)
    {
        _ = SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
        if (c is ListView)
        {
            IntPtr header = SendMessage(c.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); // LVM_GETHEADER
            if (header != IntPtr.Zero) _ = SetWindowTheme(header, "DarkMode_ItemsView", null);
        }
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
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

    public void ApplyAccent()
    {
        if (SystemInformation.HighContrast) return;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 1;
        FlatAppearance.BorderColor = BackColor = Color.FromArgb(0x16, 0x60, 0xBA);
        FlatAppearance.MouseOverBackColor = Color.FromArgb(0x11, 0x51, 0xA1);
        FlatAppearance.MouseDownBackColor = Color.FromArgb(0x0B, 0x43, 0x83);
        ForeColor = Color.White;
        Padding = new Padding(14, 3, 14, 3);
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
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), ink, fill);
    }
}

sealed class ThemedTabs : TabControl
{
    public ThemedTabs()
    {
        if (SystemInformation.HighContrast) return;
        Padding = new Point(14, 7);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        var g = e.Graphics;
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
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(rect, -3, -3), Theme.Ink, Theme.Surface);
        }
    }
}
