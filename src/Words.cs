using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>Sizes, wraps and looks like a label, but its text can be selected with the mouse and copied.</summary>
sealed class Words : Panel
{
    readonly Lines lines = new();
    (string, Font, int) measured;
    Size size;

    public Words()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        TabStop = false;
        Padding = new Padding(2, 0, 1, 0); // the text starts where a label's does
        Controls.Add(lines);
        Match();
    }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => base.Text;
        set
        {
            lines.Text = value?.ReplaceLineEndings("\r\n");
            base.Text = value;
        }
    }

    // Two pixels stay free, so a line that just fits here also fits in the text box.
    int Free => Padding.Horizontal + 2;

    public override Size GetPreferredSize(Size proposed)
    {
        int room = proposed.Width > 1 ? proposed.Width : int.MaxValue;
        if (MaximumSize.Width > 0) room = Math.Min(room, MaximumSize.Width);
        // A page asks many times over with the same width; the text is measured once for it.
        if (measured != (lines.Text, Font, room))
        {
            size = TextRenderer.MeasureText(lines.Text, Font, new Size(room == int.MaxValue ? room : Math.Max(1, room - Free), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            measured = (lines.Text, Font, room);
        }
        return new Size(Math.Max(size.Width + Free, MinimumSize.Width), Math.Max(size.Height, MinimumSize.Height));
    }

    void Match() => (lines.BackColor, lines.ForeColor) = (BackColor, ForeColor);

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); PerformLayout(); Parent?.PerformLayout(this, "Text"); }
    protected override void OnParentChanged(EventArgs e) { base.OnParentChanged(e); Match(); }
    protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); Match(); }
    protected override void OnForeColorChanged(EventArgs e) { base.OnForeColorChanged(e); Match(); }

    internal sealed class Lines : TextBox
    {
        const int WM_MOUSEWHEEL = 0x20A, EM_SETMARGINS = 0xD3;
        [DllImport("user32.dll")] static extern bool HideCaret(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        internal Lines() =>
            (Multiline, ReadOnly, BorderStyle, TabStop, WordWrap, Dock) = (true, true, BorderStyle.None, false, true, DockStyle.Fill);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SendMessage(Handle, EM_SETMARGINS, 3, 0);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (IsHandleCreated) SendMessage(Handle, EM_SETMARGINS, 3, 0);
        }

        protected override void WndProc(ref Message m)
        {
            // The page under the text scrolls, not the text.
            if (m.Msg == WM_MOUSEWHEEL && Parent != null) { SendMessage(Parent.Handle, m.Msg, m.WParam, m.LParam); return; }
            base.WndProc(ref m);
            if (Focused) HideCaret(Handle);
        }
    }
}
