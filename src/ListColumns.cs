using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>Fit a details view to its client area and keep the outer edge out of the resize hit test.</summary>
static class ListColumns
{
    public static void Attach(ListView list, int[] minimum, int details,
        string? detailExample = null, string? lastExample = null)
    {
        int last = minimum.Length - 1;
        bool pending = false, applying = false;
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
                if (list.Columns[last].Width != widths[last]) Pin(list, last, false);
                for (int i = 0; i < widths.Length; i++)
                    if (list.Columns[i].Width != widths[i]) list.Columns[i].Width = widths[i];
            }
            finally
            {
                Pin(list, last, true);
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
                int extra = Math.Max(0, available - widths.Sum() - list.LogicalToDeviceUnits(156));
                widths[details] += extra / 3;
                if (detailExample != null) widths[details] = Math.Max(widths[details], Cell(detailExample));
                widths[0] = Math.Max(limits[0], available - widths.Sum());
                Apply();
            });
        }

        list.ColumnWidthChanging += (_, e) =>
        {
            if (e.ColumnIndex != last) return;
            e.NewWidth = list.Columns[last].Width;
            e.Cancel = true;
        };
        // A drag or a double-click on an inner divider redistributes the same space.
        // Leave the trailing date in place unless its own left divider is moved.
        list.ColumnWidthChanged += (_, e) =>
        {
            int i = e.ColumnIndex;
            if (applying || i < 0 || i >= last || fittedWidth == 0 || list.ClientSize.Width != fittedWidth) return;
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
