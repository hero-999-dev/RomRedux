using System.Drawing.Drawing2D;

namespace RomRedux;

/// <summary>One row per ready drive: a box that takes it into the scan, a bar of how full it is, free and total space.</summary>
public sealed class DiskPanel : Control
{
    public int RowHeight => LogicalToDeviceUnits(30);

    readonly List<(string Root, string Name, long Total, long Free, string? Note, bool External)> rows = [];
    readonly Dictionary<string, ThemedCheck> boxes = new(StringComparer.OrdinalIgnoreCase);
    readonly ToolTip tip = new();
    bool choosable, filling;

    /// <summary>Whether a scan looks at this drive, given its root.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string, bool> Scans { get; set; } = _ => true;
    /// <summary>The user ticked or unticked a drive.</summary>
    internal event Action<string, bool>? Chosen;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Choosable
    {
        get => choosable;
        set
        {
            choosable = value;
            foreach (var (root, box) in boxes) box.Enabled = value && Compressible(root);
        }
    }

    bool Compressible(string root) => rows.Any(r => r.Note == null && r.Root.Equals(root, StringComparison.OrdinalIgnoreCase));

    internal static string NothingChosen => L.T("Taranacak disk seçilmedi. Pencerenin üstünden en az bir diski işaretle.");
    static string ChooseHint => L.F("İşaretli diskler “{0}” düğmesiyle taranır.", L.T("Bilgisayarı tara"));

    /// <summary>The roots of the ticked drives, in the order they are shown.</summary>
    internal string[] ToScan() => [.. rows.Where(r => r.Note == null && boxes[r.Root].Checked).Select(r => r.Root)];

    // The boxes outlive a reload, so that one keeps the focus while the free space is read again.
    void PlaceBoxes()
    {
        filling = true;
        foreach (string gone in boxes.Keys.Where(k => !rows.Any(r => r.Root.Equals(k, StringComparison.OrdinalIgnoreCase))).ToArray())
        {
            boxes[gone].Dispose();
            boxes.Remove(gone);
        }
        foreach (var (root, name, _, _, note, external) in rows)
        {
            if (!boxes.TryGetValue(root, out ThemedCheck? box))
            {
                box = boxes[root] = new ThemedCheck { AutoEllipsis = true, UseMnemonic = false, Font = new Font(Font, FontStyle.Bold) };
                box.CheckedChanged += (_, _) => { if (!filling) Chosen?.Invoke(root, box.Checked); };
                Controls.Add(box);
            }
            box.Text = name;
            box.Checked = note == null && Scans(root);
            box.Enabled = choosable && note == null;
            string hint = (external ? name + "\n" : "") + (note ?? ChooseHint); // a long name may be cut off in the row
            box.AccessibleDescription = note ?? ChooseHint;
            if (tip.GetToolTip(box) != hint) tip.SetToolTip(box, hint);
        }
        filling = false;
        MoveBoxes();
    }

    void MoveBoxes()
    {
        for (int i = 0; i < rows.Count; i++)
            if (boxes.TryGetValue(rows[i].Root, out ThemedCheck? box))
            {
                box.Bounds = new Rectangle(LogicalToDeviceUnits(2), i * RowHeight, LogicalToDeviceUnits(158), RowHeight);
                box.TabIndex = i;
            }
    }

    /// <summary>The whole row answers, not only the small box.</summary>
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        int row = e.Y / RowHeight;
        if (e.Button == MouseButtons.Left && row >= 0 && row < rows.Count && boxes[rows[row].Root] is { Enabled: true } box) box.Checked = !box.Checked;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tip.Dispose();
        base.Dispose(disposing);
    }
    string[] preferred = [];

    internal void Prioritize(IEnumerable<string> paths)
    {
        string[] volumes = SelectionPreview.Volumes(paths);
        if (preferred.SequenceEqual(volumes, StringComparer.OrdinalIgnoreCase)) return;
        preferred = volumes;
        if (Parent is Panel strip) strip.AutoScrollPosition = Point.Empty;
        SortRows();
        MoveBoxes();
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

    /// <summary>What a scan found on each drive, and why it left the others out.</summary>
    internal static string ScanNote(IReadOnlyCollection<string> scanned, IReadOnlyCollection<Suggestion>? found)
    {
        var drives = new List<(string Name, string Format)>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                    drives.Add((drive.Name, drive.DriveFormat));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Pulled out meanwhile.
            }
        }
        return ScanNote(drives, scanned, found);
    }

    internal static string ScanNote(IReadOnlyCollection<(string Name, string Format)> drives, IReadOnlyCollection<string> scanned,
        IReadOnlyCollection<Suggestion>? found)
    {
        static string Short(string root) => Path.TrimEndingDirectorySeparator(root).TrimEnd(Path.DirectorySeparatorChar);
        var ignore = StringComparer.OrdinalIgnoreCase;
        string note = L.F("Taranan diskler: {0}.", string.Join(", ", scanned.Select(root =>
            L.F("{0} ({1:N0} öneri)", Short(root), found?.Count(s => ignore.Equals(Native.VolumeOf(s.Path), root)) ?? 0))));
        string[] other = [.. drives.Where(d => d.Format != "NTFS").Select(d => $"{Short(d.Name)} ({d.Format})")];
        if (other.Length > 0) note += " " + L.F("NTFS olmadığı için atlanan: {0}.", string.Join(", ", other));
        string[] left = [.. drives.Where(d => d.Format == "NTFS" && !scanned.Contains(d.Name, ignore)).Select(d => Short(d.Name))];
        if (left.Length > 0) note += " " + L.F("İşaretli olmadığı için taranmayan: {0}.", string.Join(", ", left));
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
                bool external = Native.IsExternal(drive);
                string kind = external ? "  " + L.T("harici") : "";
                rows.Add((drive.Name, drive.Name.TrimEnd('\\') + kind + label, drive.TotalSize, drive.AvailableFreeSpace, Note(drive.DriveFormat), external));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A drive pulled out between the list and the read is simply not shown.
            }
        }
        SortRows();
        PlaceBoxes();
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

        for (int i = 0; i < rows.Count; i++)
        {
            var (_, _, total, free, note, _) = rows[i];
            int y = i * rowHeight;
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
