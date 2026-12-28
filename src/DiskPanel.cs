using System.Drawing.Drawing2D;

namespace RomRedux;

/// <summary>One row per ready drive: name, a bar of how full it is, free and total space.</summary>
public sealed class DiskPanel : Control
{
    public int RowHeight => LogicalToDeviceUnits(30);

    readonly List<(string Root, string Name, long Total, long Free, string? Note)> rows = [];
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

    /// <summary>What stands in place of the bar when Windows cannot compress on a drive, or null when it can.</summary>
    internal static string? Note(string format) => format == "NTFS" ? null : L.F("{0} biçiminde · sıkıştırılamaz", format);

    /// <summary>Which drives a scan looked at, and why it left the others out.</summary>
    internal static string ScanNote()
    {
        var drives = new List<(string Name, string Format, bool Fixed)>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                    drives.Add((drive.Name.TrimEnd('\\'), drive.DriveFormat, drive.DriveType == DriveType.Fixed));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Pulled out meanwhile.
            }
        }
        return ScanNote(drives);
    }

    /// <summary>The same rule as <see cref="Native.ScanRoots"/>: fixed NTFS drives are scanned.</summary>
    internal static string ScanNote(IReadOnlyCollection<(string Name, string Format, bool Fixed)> drives)
    {
        string note = L.F("Taranan diskler: {0}.", string.Join(", ", drives.Where(d => d.Fixed && d.Format == "NTFS").Select(d => d.Name)));
        string[] other = [.. drives.Where(d => d.Format != "NTFS").Select(d => $"{d.Name} ({d.Format})")];
        if (other.Length > 0) note += " " + L.F("NTFS olmadığı için atlanan: {0}.", string.Join(", ", other));
        string[] portable = [.. drives.Where(d => !d.Fixed && d.Format == "NTFS").Select(d => d.Name)];
        if (portable.Length > 0) note += " " + L.F("Çıkarılabilir disk taranmaz, klasörünü elle ekle: {0}.", string.Join(", ", portable));
        return note;
    }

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
                rows.Add((drive.Name, drive.Name.TrimEnd('\\') + label, drive.TotalSize, drive.AvailableFreeSpace, Note(drive.DriveFormat)));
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
            var (_, name, total, free, note) = rows[i];
            int y = i * rowHeight;
            TextRenderer.DrawText(g, name, bold, new Rectangle(0, y, nameWidth - gap, rowHeight), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

            var bar = new Rectangle(nameWidth, y + (int)(10 * s), Width - nameWidth - infoWidth - percentWidth - gap, rowHeight - (int)(20 * s));
            if (note != null)
                TextRenderer.DrawText(g, note, Font, new Rectangle(nameWidth, y, Width - nameWidth - infoWidth - gap, rowHeight), Theme.Warn,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            else if (bar.Width > 40)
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
