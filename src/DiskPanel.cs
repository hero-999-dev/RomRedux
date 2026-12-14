using System.Drawing.Drawing2D;

namespace RomRedux;

/// <summary>One row per ready drive: name, a bar of how full it is, free and total space.</summary>
public sealed class DiskPanel : Control
{
    const int RowHeight = 30;

    readonly List<(string Name, long Total, long Free)> rows = [];

    public DiskPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    float Dpi => DeviceDpi / 96f;

    public void Reload()
    {
        rows.Clear();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            try
            {
                if (!drive.IsReady) continue;
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "" : "  " + drive.VolumeLabel;
                rows.Add((drive.Name.TrimEnd('\\') + label, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A drive pulled out between the list and the read is simply not shown.
            }
        }
        int height = Math.Max(1, rows.Count) * (int)(RowHeight * Dpi);
        if (Height != height) Height = height;
        Invalidate();
    }

    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Dpi;
        int rowHeight = (int)(RowHeight * s), nameWidth = (int)(170 * s), infoWidth = (int)(230 * s), gap = (int)(10 * s);
        using var bold = new Font(Font, FontStyle.Bold);

        for (int i = 0; i < rows.Count; i++)
        {
            var (name, total, free) = rows[i];
            int y = i * rowHeight;
            TextRenderer.DrawText(g, name, bold, new Rectangle(0, y, nameWidth, rowHeight), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            var bar = new Rectangle(nameWidth, y + (int)(7 * s), Width - nameWidth - infoWidth - gap, rowHeight - (int)(14 * s));
            if (bar.Width > 40)
            {
                double used = total > 0 ? 1.0 - (double)free / total : 0;
                Color fill = used >= 0.95 ? Color.FromArgb(0xD6, 0x45, 0x45)
                    : used >= 0.85 ? Color.FromArgb(0xE0, 0x8A, 0x1E)
                    : Color.FromArgb(0x2F, 0x7D, 0xE1);
                using (GraphicsPath back = Rounded(bar, bar.Height / 2))
                using (var backBrush = new SolidBrush(Color.FromArgb(0xE3, 0xE6, 0xEA)))
                    g.FillPath(backBrush, back);
                var usedRect = new Rectangle(bar.X, bar.Y, Math.Max(bar.Height, (int)(bar.Width * used)), bar.Height);
                using (GraphicsPath front = Rounded(usedRect, bar.Height / 2))
                using (var frontBrush = new SolidBrush(fill))
                    g.FillPath(frontBrush, front);
                TextRenderer.DrawText(g, "%" + (used * 100).ToString("N0", Fmt.Tr) + " dolu", Font, bar,
                    used > 0.55 ? Color.White : Color.FromArgb(0x30, 0x36, 0x3D),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            TextRenderer.DrawText(g, $"{Fmt.Bytes(free)} boş · {Fmt.Bytes(total)}", Font,
                new Rectangle(Width - infoWidth, y, infoWidth, rowHeight), ForeColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }
}
