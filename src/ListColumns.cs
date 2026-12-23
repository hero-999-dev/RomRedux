using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>
/// A list that does not report every ticked row again while its window is being created.
/// Nothing has changed then, but each report made the page work out the whole selection once per row.
/// </summary>
sealed class QuietList : ListView
{
    bool creating;

    protected override void OnHandleCreated(EventArgs e)
    {
        creating = true;
        try { base.OnHandleCreated(e); }
        finally { creating = false; }
    }

    protected override void OnItemChecked(ItemCheckedEventArgs e) { if (!creating) base.OnItemChecked(e); }

    /// <summary>The one column whose cells have their own colour, if any.</summary>
    public int Coloured = -1;

    public QuietList() => DoubleBuffered = true;

    // Only the heading is drawn here. Windows draws the rows itself: asking for every cell made a full list take ten times as long.
    protected override void WndProc(ref Message m)
    {
        const int Reflected = 0x2000 + 0x4E, CustomDraw = -12;
        const int List = 1, Row = 0x10001, Cell = 0x30001, AskMore = 0x20;
        if (m.Msg != Reflected || !OwnerDraw || Marshal.PtrToStructure<Notice>(m.LParam).Code != CustomDraw)
        {
            base.WndProc(ref m);
            return;
        }
        m.Result = 0;
        var draw = Marshal.PtrToStructure<Drawing>(m.LParam);
        if (draw.Stage == List || draw.Stage == Row && Coloured >= 0) m.Result = AskMore;
        else if (draw.Stage == Row && draw.Item >= 0 && draw.Item < Items.Count)
        {
            draw.Text = ColorTranslator.ToWin32(Items[(int)draw.Item].ForeColor);
            Marshal.StructureToPtr(draw, m.LParam, false);
        }
        else if (draw.Stage == Cell && draw.Item >= 0 && draw.Item < Items.Count)
        {
            var cells = Items[(int)draw.Item].SubItems;
            draw.Text = ColorTranslator.ToWin32(draw.Column == Coloured && Coloured < cells.Count ? cells[Coloured].ForeColor : ForeColor);
            Marshal.StructureToPtr(draw, m.LParam, false);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Notice { public nint From, Id; public int Code; }

    /// <summary>The start of NMLVCUSTOMDRAW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Drawing
    {
        public Notice Head;
        public int Stage;
        public nint Surface;
        public int Left, Top, Right, Bottom;
        public nint Item;
        public int State;
        public nint Data;
        public int Text, Back, Column;
    }
}

/// <summary>Fit a details view to its client area and keep the outer edge out of the resize hit test.</summary>
static class ListColumns
{
    public static void Attach(ListView list, int[] minimum, int details,
        string? detailExample = null, string? lastExample = null)
    {
        int last = minimum.Length - 1;
        // Where the list is too narrow for every column, the date of the last compression gives its room to the path.
        bool pending = false, applying = false, narrow = false;
        int fittedWidth = 0;
        int[] widths = new int[minimum.Length];
        int[] limits = new int[minimum.Length];

        int Cell(string sample) => TextRenderer.MeasureText(sample, list.Font).Width + list.LogicalToDeviceUnits(14);

        int Heading(int i)
        {
            string title = list.Columns[i].Text.TrimEnd(' ', '▲', '▼');
            if (list.HeaderStyle == ColumnHeaderStyle.Clickable) title += " ▼";
            return TextRenderer.MeasureText(title, list.Font).Width + list.LogicalToDeviceUnits(12);
        }

        void Apply()
        {
            applying = true;
            list.BeginUpdate();
            try
            {
                // The native flag blocks programmatic resizing too, e.g. the flexible suggestion.
                Pin(list, last - 1, false);
                if (list.Columns[last].Width != widths[last]) Pin(list, last, false);
                for (int i = 0; i < widths.Length; i++)
                    if (list.Columns[i].Width != widths[i]) list.Columns[i].Width = widths[i];
            }
            finally
            {
                Pin(list, last, true);
                Pin(list, last - 1, narrow);
                list.EndUpdate();
                applying = false;
            }
        }

        void Fit(bool refresh = false)
        {
            // Moving a divider can change only the height for one frame. Do not lose other
            // manual widths unless the usable width (including the vertical scrollbar) changes.
            if (refresh) fittedWidth = 0;
            if (pending || !list.IsHandleCreated || fittedWidth == list.ClientSize.Width) return;
            pending = true;
            list.BeginInvoke(() =>
            {
                pending = false;
                if (!list.IsHandleCreated || list.ClientSize.Width <= 0 || fittedWidth == list.ClientSize.Width) return;
                fittedWidth = list.ClientSize.Width;
                int available = fittedWidth - 1;
                widths[0] = 0;
                for (int i = 0; i < widths.Length; i++)
                {
                    limits[i] = Heading(i);
                    if (i == last && lastExample != null) limits[i] = Math.Max(limits[i], Cell(lastExample));
                    if (i > 0) widths[i] = Math.Max(limits[i], list.LogicalToDeviceUnits(minimum[i]));
                }

                // The flexible explanation must still have room after a manual drag.
                limits[details] = widths[details];
                // The path can elide before the last measurement loses its date or time.
                int detail = detailExample == null ? 0 : Math.Max(0, Cell(detailExample) - widths[details]);
                narrow = lastExample != null && available - widths.Sum() - detail < list.LogicalToDeviceUnits(110);
                if (narrow)
                {
                    widths[last] = limits[last] = 0;
                    // The figures always fit the minimum; a long translated heading may shorten.
                    for (int i = 1; i < details; i++) widths[i] = limits[i] = list.LogicalToDeviceUnits(minimum[i]);
                }
                int extra = Math.Max(0, available - widths.Sum() - list.LogicalToDeviceUnits(156));
                widths[details] += extra / 3;
                if (detailExample != null)
                {
                    // Never wider than the view: the columns must not start to scroll sideways.
                    int most = available - (widths.Sum() - widths[details]) - limits[0];
                    widths[details] = Math.Max(widths[details], Math.Min(most, Cell(detailExample)));
                }
                widths[0] = Math.Max(limits[0], available - widths.Sum());
                Apply();
            });
        }

        list.ColumnWidthChanging += (_, e) =>
        {
            if (e.ColumnIndex < (narrow ? last - 1 : last)) return;
            e.NewWidth = list.Columns[e.ColumnIndex].Width;
            e.Cancel = true;
        };
        // A drag or a double-click on an inner divider redistributes the same space.
        // Leave the trailing date in place unless its own left divider is moved.
        list.ColumnWidthChanged += (_, e) =>
        {
            int i = e.ColumnIndex;
            if (applying || i < 0 || i >= (narrow ? last - 1 : last) || fittedWidth == 0 || list.ClientSize.Width != fittedWidth) return;
            int other = i < details ? details : last;
            int total = widths[i] + widths[other];
            widths[i] = Math.Clamp(list.Columns[i].Width, limits[i], total - limits[other]);
            widths[other] = total - widths[i];
            Apply();
        };
        list.HandleCreated += (_, _) => Fit(refresh: true);
        list.ClientSizeChanged += (_, _) => Fit();
        list.FontChanged += (_, _) => Fit(refresh: true);
        list.HandleDestroyed += (_, _) => pending = false;
    }

    // Preserve native alignment and sort flags. Cancelling ColumnWidthChanging alone still
    // leaves a resize cursor and a transient scroll range during a live drag.
    static void Pin(ListView list, int index, bool enabled)
    {
        const int LVM_GETCOLUMNW = 0x105F, LVM_SETCOLUMNW = 0x1060;
        const int LVCF_FMT = 1, LVCFMT_FIXED_WIDTH = 0x100;
        var column = new Column { mask = LVCF_FMT };
        if (!list.IsHandleCreated || SendMessage(list.Handle, LVM_GETCOLUMNW, index, ref column) == 0) return;
        if (((column.fmt & LVCFMT_FIXED_WIDTH) != 0) == enabled) return;
        column.fmt ^= LVCFMT_FIXED_WIDTH;
        _ = SendMessage(list.Handle, LVM_SETCOLUMNW, index, ref column);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Column
    {
        public int mask, fmt, cx;
        public nint pszText;
        public int cchTextMax, iSubItem, iImage, iOrder, cxMin, cxDefault, cxIdeal;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint SendMessage(nint hwnd, int message, nint index, ref Column column);
}
