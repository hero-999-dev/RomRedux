using System.Drawing.Drawing2D;

namespace RomRedux;

/// <summary>One row per ready drive: name, a bar of how full it is, free and total space.</summary>
public sealed class DiskPanel : Control
{
    public int RowHeight => LogicalToDeviceUnits(30);

    readonly List<(string Root, string Name, long Total, long Free)> rows = [];
    string[] preferred = [];

    internal void Prioritize(IEnumerable<string> paths)
    {
        string[] volumes = SelectionPreview.Volumes(paths);
        if (preferred.SequenceEqual(volumes, StringComparer.OrdinalIgnoreCase)) return;
        preferred = volumes;
        if (Parent is Panel strip) strip.AutoScrollPosition = Point.Empty;
        SortRows();
        Invalidate();
    }

    void SortRows()
    {
        var sorted = rows.OrderBy(r => SelectionPreview.Rank(r.Root, preferred))
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        rows.Clear();
        rows.AddRange(sorted);
    }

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
                rows.Add((drive.Name, drive.Name.TrimEnd('\\') + label, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A drive pulled out between the list and the read is simply not shown.
            }
        }
        SortRows();
        int height = Math.Max(1, rows.Count) * RowHeight;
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
        int rowHeight = RowHeight, nameWidth = (int)(170 * s), infoWidth = (int)(212 * s), gap = (int)(10 * s);
        int percentWidth = Math.Max(LogicalToDeviceUnits(90), TextRenderer.MeasureText(g, L.F("{0} dolu", Fmt.Pct(100)), Font).Width + gap);
        using var bold = new Font(Font, FontStyle.Bold);

        for (int i = 0; i < rows.Count; i++)
        {
            var (_, name, total, free) = rows[i];
            int y = i * rowHeight;
            TextRenderer.DrawText(g, name, bold, new Rectangle(0, y, nameWidth - gap, rowHeight), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

            var bar = new Rectangle(nameWidth, y + (int)(10 * s), Width - nameWidth - infoWidth - percentWidth - gap, rowHeight - (int)(20 * s));
            if (bar.Width > 40)
            {
                double used = total > 0 ? Math.Clamp(1.0 - (double)free / total, 0, 1) : 0;
                Color fill = used >= 0.95 ? Color.FromArgb(0xD6, 0x45, 0x45)
                    : used >= 0.85 ? Color.FromArgb(0xE0, 0x8A, 0x1E)
                    : Theme.Accent;
                using (GraphicsPath back = Rounded(bar, bar.Height / 2))
                using (var backBrush = new SolidBrush(Theme.BarBack))
                    g.FillPath(backBrush, back);
                int pixels = (int)Math.Round(bar.Width * used);
                if (pixels > 0)
                {
                    using var front = Rounded(new Rectangle(bar.X, bar.Y, Math.Max(bar.Height, pixels), bar.Height), bar.Height / 2);
                    using var brush = new SolidBrush(fill);
                    var state = g.Save();
                    g.SetClip(new Rectangle(bar.X, bar.Y, pixels, bar.Height), CombineMode.Intersect);
                    g.FillPath(brush, front);
                    g.Restore(state);
                }
                TextRenderer.DrawText(g, L.F("{0} dolu", Fmt.Pct(used * 100)), Font,
                    new Rectangle(bar.Right + gap, y, percentWidth, rowHeight), Theme.BarText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            TextRenderer.DrawText(g, L.F("{0} boş · {1}", Fmt.Bytes(free), Fmt.Bytes(total)), Font,
                new Rectangle(Width - infoWidth, y, infoWidth, rowHeight), ForeColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }
}
