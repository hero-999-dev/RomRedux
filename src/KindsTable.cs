using System.Drawing.Drawing2D;

namespace RomRedux;

/// <summary>What is compressed on the left and what is not on the right, each in a frame of its own; both frames are equally tall.</summary>
sealed class KindsTable : TableLayoutPanel
{
    const int Inside = 10, Gap = 10;
    readonly Words[] texts;

    public KindsTable(Font heading)
    {
        DoubleBuffered = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = new Padding(0, 0, 0, 8);
        ColumnCount = 3;
        RowCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Gap));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Words Put(string text, int column, int row)
        {
            var words = new Words
            {
                Text = text, ForeColor = row == 0 ? Theme.Ink : Theme.Muted,
                Margin = row == 0 ? new Padding(Inside, Inside, Inside, 4) : new Padding(Inside, 0, Inside, Inside),
            };
            if (row == 0) words.Font = heading;
            Controls.Add(words, column, row);
            return words;
        }
        texts = [Put("✓ " + FileKinds.Yes, 0, 0), Put(FileKinds.YesList, 0, 1), Put("✕ " + FileKinds.No, 2, 0), Put(FileKinds.NoList, 2, 1)];
    }

    /// <summary>The whole width for both frames; the texts wrap inside their own half.</summary>
    public void Fit(int width)
    {
        SuspendLayout();
        MinimumSize = MaximumSize = new Size(width, 0);
        int half = (width - (int)ColumnStyles[1].Width) / 2 - texts[0].Margin.Horizontal - 1;
        foreach (Words text in texts) text.MaximumSize = new Size(Math.Max(60, half), 0);
        ResumeLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int[] widths = GetColumnWidths();
        if (widths.Length < 3) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Theme.Line);
        var radius = new Size(LogicalToDeviceUnits(10), LogicalToDeviceUnits(10));
        e.Graphics.DrawRoundedRectangle(pen, new Rectangle(0, 0, widths[0] - 1, Height - 1), radius);
        e.Graphics.DrawRoundedRectangle(pen, new Rectangle(widths[0] + widths[1], 0, widths[2] - 1, Height - 1), radius);
    }
}
