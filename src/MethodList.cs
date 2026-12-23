namespace RomRedux;

/// <summary>
/// Every compression method side by side, each with the size and saving it is estimated to give the checked rows.
/// A native list box, so arrow keys, focus and screen readers work as usual.
/// </summary>
sealed class MethodList : ListBox
{
    sealed class Choice(string label)
    {
        public readonly string Label = label;
        public readonly string Name = label.Split(" — ")[0], About = label.Split(" — ")[^1];
        public string Size = "–", Saving = "–";
        public override string ToString() => $"{Label}. {SizeTitle} {Size}. {SavingTitle} {Saving}";
    }

    static string SizeTitle => L.T("Tahmini boyut");
    static string SavingTitle => L.T("Kazanç");
    readonly Font bold;
    readonly ToolTip tip = new();
    int hovered = -1, lines = 3;

    public MethodList(Font font)
    {
        Font = font;
        bold = new Font(font, FontStyle.Bold);
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        MultiColumn = true;
        BorderStyle = BorderStyle.FixedSingle;
        Margin = Padding.Empty;
        AccessibleName = L.T("Yöntem:").TrimEnd(':', ' ');
    }

    public void Add(string label) => Items.Add(new Choice(label));

    public void Show(Func<int, (string Size, string Saving)> estimate)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            var choice = (Choice)Items[i];
            var (size, saving) = estimate(i);
            if (choice.Size == size && choice.Saving == saving) continue;
            (choice.Size, choice.Saving) = (size, saving);
            if (IsHandleCreated) Invalidate(GetItemRectangle(i));
        }
    }

    int RowHeight(int rows) => rows * (Font.Height + LogicalToDeviceUnits(1)) + LogicalToDeviceUnits(10);

    static int Frame => 2 * SystemInformation.BorderSize.Height;

    /// <summary>The height the cards take on a page this high: on a low one the size takes the description's place beside the name.</summary>
    public int Measure(int page)
    {
        int rows = page >= LogicalToDeviceUnits(350) ? 3 : 2;
        if (rows != lines) { lines = rows; Invalidate(); }
        return RowHeight(rows) + Frame;
    }

    /// <summary>One card per column, all as wide as the room allows, so nothing scrolls.</summary>
    public void Fit(Rectangle room)
    {
        if (Items.Count == 0 || room.Width <= Frame || room.Height <= Frame) return;
        Bounds = room;
        int row = Math.Clamp(room.Height - Frame, 1, 255), column = Math.Max(1, (room.Width - Frame) / Items.Count);
        if (ItemHeight != row) ItemHeight = row;
        if (ColumnWidth != column) ColumnWidth = column;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = IndexFromPoint(e.Location);
        if (index == hovered) return;
        hovered = index;
        tip.SetToolTip(this, index < 0 ? null : ((Choice)Items[index]).Label + "\n" + SelectionPreview.GainHint);
    }

    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var choice = (Choice)Items[e.Index];
        // The state comes from Windows: while a card is being left, SelectedIndex still names it and it would stay marked.
        bool on = (e.State & DrawItemState.Selected) != 0, contrast = SystemInformation.HighContrast;
        var g = e.Graphics;
        using (var fill = new SolidBrush(on ? contrast ? SystemColors.Highlight : Theme.Soft : Theme.Surface)) g.FillRectangle(fill, e.Bounds);
        if (on && !contrast)
            using (var accent = new SolidBrush(Enabled ? Theme.Accent : Theme.Muted))
                g.FillRectangle(accent, e.Bounds.X, e.Bounds.Y, LogicalToDeviceUnits(3), e.Bounds.Height);
        if (e.Index < Items.Count - 1)
            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Y, e.Bounds.Right - 1, e.Bounds.Bottom);

        Color ink = !Enabled ? Theme.Muted : contrast && on ? SystemColors.HighlightText : Theme.Ink;
        Color soft = contrast ? ink : Theme.Muted;
        int left = e.Bounds.X + LogicalToDeviceUnits(9), width = e.Bounds.Right - LogicalToDeviceUnits(6) - left;
        int step = Font.Height + LogicalToDeviceUnits(1), y = e.Bounds.Y + LogicalToDeviceUnits(5);
        const TextFormatFlags flat = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        void Line(string title, string value, bool head = false)
        {
            var box = new Rectangle(left, y, width, step);
            Font first = head ? bold : Font, second = head ? Font : bold;
            int gap = LogicalToDeviceUnits(6), used = TextRenderer.MeasureText(g, value, second, Size.Empty, flat).Width + gap;
            if (head) used = Math.Min(used, Math.Max(0, width - TextRenderer.MeasureText(g, title, first, Size.Empty, flat).Width));
            var end = new Rectangle(box.Right - used + gap, y, Math.Max(0, used - gap), step);
            TextRenderer.DrawText(g, value, second, end, head ? soft : ink, flat | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
            box.Width -= used;
            TextRenderer.DrawText(g, title, first, box, head ? ink : soft, flat | TextFormatFlags.EndEllipsis);
            y += step;
        }
        Line(choice.Name, lines == 2 ? choice.Size : choice.About, head: true);
        if (lines > 2) Line(SizeTitle, choice.Size);
        Line(SavingTitle, choice.Saving);
        if ((e.State & DrawItemState.Focus) != 0 && Focused && ShowFocusCues) FocusRing.Draw(g, new Rectangle(e.Bounds.X + LogicalToDeviceUnits(5), e.Bounds.Y + 2, e.Bounds.Width - LogicalToDeviceUnits(8), e.Bounds.Height - 4), Theme.Accent, this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { bold.Dispose(); tip.Dispose(); }
        base.Dispose(disposing);
    }
}
