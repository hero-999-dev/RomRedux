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

    public static Color Warn => Dark ? Color.FromArgb(0xE8, 0xB0, 0x4A) : Color.FromArgb(0x8A, 0x5A, 0x00);
    public static Color Bad => Dark ? Color.FromArgb(0xFF, 0x80, 0x66) : Color.FromArgb(0xB0, 0x3A, 0x1E);
    public static Color Link => Dark ? Color.FromArgb(0x6C, 0xB4, 0xFF) : Color.FromArgb(0x1F, 0x5F, 0x9E);
    public static Color BarBack => Dark ? Color.FromArgb(0x3A, 0x3F, 0x46) : Color.FromArgb(0xE3, 0xE6, 0xEA);
    public static Color BarText => Dark ? Color.FromArgb(0xE6, 0xE8, 0xEB) : Color.FromArgb(0x30, 0x36, 0x3D);

    static readonly Color ButtonBack = Color.FromArgb(0x33, 0x37, 0x3D), ButtonLine = Color.FromArgb(0x5A, 0x60, 0x68), ButtonHover = Color.FromArgb(0x40, 0x46, 0x4E);

    /// <summary>
    /// What WinForms' dark mode leaves light: buttons drawn flat in dark grey, list headers and scroll bars given
    /// Windows' own dark look. Every control added later gets the same.
    /// </summary>
    public static void Apply(Control root)
    {
        if (!Dark) return;
        Style(root);
        root.ControlAdded += (_, e) => { if (e.Control != null) Apply(e.Control); };
        foreach (Control child in root.Controls) Apply(child);
    }

    static void Style(Control c)
    {
        switch (c)
        {
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = ButtonBack;
                b.ForeColor = BarText;
                b.FlatAppearance.BorderColor = ButtonLine;
                b.FlatAppearance.MouseOverBackColor = ButtonHover;
                break;
            case ListView list:
                list.OwnerDraw = true;
                list.DrawColumnHeader += DrawHead;
                list.DrawItem += (_, e) => e.DrawDefault = true;
                list.DrawSubItem += (_, e) => e.DrawDefault = true;
                if (c.IsHandleCreated) DarkFrame(c); else c.HandleCreated += (_, _) => DarkFrame(c);
                break;
            case TreeView:
                if (c.IsHandleCreated) DarkFrame(c); else c.HandleCreated += (_, _) => DarkFrame(c);
                break;
        }
    }

    static void DrawHead(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using (var fill = new SolidBrush(ButtonBack)) e.Graphics.FillRectangle(fill, e.Bounds);
        using (var pen = new Pen(ButtonLine))
        {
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

/// <summary>A tab strip that draws itself dark when the window is dark; light, it is the ordinary one.</summary>
sealed class ThemedTabs : TabControl
{
    public ThemedTabs()
    {
        if (!Theme.Dark) return;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color back = Parent?.BackColor ?? BackColor;
        Color line = Color.FromArgb(0x5A, 0x60, 0x68);
        e.Graphics.Clear(back);
        if (TabCount > 0)
        {
            Rectangle page = DisplayRectangle;
            page.Inflate(3, 3);
            using var pen = new Pen(line);
            e.Graphics.DrawRectangle(pen, page.X, page.Y, page.Width - 1, page.Height - 1);
        }
        for (int i = 0; i < TabCount; i++)
        {
            Rectangle r = GetTabRect(i);
            bool on = i == SelectedIndex;
            if (on) r.Inflate(0, 2);
            using (var fill = new SolidBrush(on ? (SelectedTab?.BackColor ?? back) : Color.FromArgb(0x2B, 0x2F, 0x34)))
                e.Graphics.FillRectangle(fill, r);
            using (var pen = new Pen(line))
                e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - (on ? 0 : 1));
            TextRenderer.DrawText(e.Graphics, TabPages[i].Text, Font, r, on ? Color.White : Color.FromArgb(0xC8, 0xCC, 0xD1),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }
}
