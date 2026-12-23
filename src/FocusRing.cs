using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>
/// Shows where the keyboard is: a thin ring instead of Windows' dotted line, and only while the keyboard is used.
/// Windows shows its mark from the first Tab or arrow key on until the window closes; here a click takes it away again.
/// The window also hears of left clicks from here.
/// </summary>
sealed class FocusRing : IMessageFilter
{
    static bool watching;

    public static void Watch()
    {
        if (watching) return;
        watching = true;
        Application.AddMessageFilter(new FocusRing());
    }

    public static void Draw(Graphics g, Rectangle bounds, Color color, Control owner)
    {
        if (SystemInformation.HighContrast) { ControlPaint.DrawFocusRectangle(g, bounds); return; }
        var before = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int round = owner.LogicalToDeviceUnits(5);
        using var pen = new Pen(color, owner.DeviceDpi / 96f);
        g.DrawRoundedRectangle(pen, new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1), new Size(round, round));
        g.SmoothingMode = before;
    }

    public bool PreFilterMessage(ref Message m)
    {
        const int Change = 0x127, HideFocus = 0x10001; // WM_CHANGEUISTATE, UIS_SET | UISF_HIDEFOCUS
        // The left, right and middle button. Windows tells the parts of the window, and does nothing when it is hidden already.
        if (m.Msg is 0x201 or 0x204 or 0x207) _ = SendMessage(GetAncestor(m.HWnd, 2), Change, HideFocus, 0);
        if (m.Msg == 0x201 && Control.FromChildHandle(m.HWnd) is { } part && part.FindForm() is MainForm window)
            window.Clicked(part, new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF)));
        return false;
    }

    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint w, nint l);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint window, uint which);
}

/// <summary>Windows' own check box with our ring around its text.</summary>
sealed class ThemedCheck : CheckBox
{
    protected override bool ShowFocusCues => SystemInformation.HighContrast && base.ShowFocusCues;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (SystemInformation.HighContrast || !Focused || !base.ShowFocusCues) return;
        int box = LogicalToDeviceUnits(15);
        FocusRing.Draw(e.Graphics, new Rectangle(box, 0, Width - box, Height), Theme.Accent, this);
    }
}
