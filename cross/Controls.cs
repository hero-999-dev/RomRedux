using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace RomRedux;

/// <summary>A list with columns, ticks and headings that can sort: what the Windows ListView does for RomRedux.</summary>
sealed class Table : Grid
{
    public readonly ListBox List = new() { SelectionMode = SelectionMode.Multiple };
    readonly double[] widths;
    readonly bool[] right;
    readonly bool checks;
    readonly TextBlock[] heads;
    readonly List<TableRow> rows = [];

    public event Action<int>? HeadClicked;
    public event Action? CheckChanged;

    public Table(string[] titles, double[] widths, bool[] right, bool checks, bool sortable)
    {
        this.widths = widths;
        this.right = right;
        this.checks = checks;
        // The rows and the head scroll sideways together when the window is narrower than the columns;
        // the path column takes whatever room is left and shortens its text first.
        var inner = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            MinWidth = (checks ? CheckWidth : 0) + PathMinWidth + widths.Skip(1).Sum() + 2 * RowInset,
        };
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = inner,
        };
        // Inside a sideways scroller the columns would get endless room: give them the visible width instead.
        inner.HorizontalAlignment = HorizontalAlignment.Left;
        scroller.SizeChanged += (_, e) => inner.Width = Math.Max(inner.MinWidth, e.NewSize.Width);
        Children.Add(scroller);
        ScrollViewer.SetHorizontalScrollBarVisibility(List, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        Grid header = Line();
        // Match the list's border and the compact Fluent item insets on both sides.
        header.Margin = new Thickness(RowInset, 0, RowInset, 0);
        heads = new TextBlock[titles.Length];
        for (int i = 0; i < titles.Length; i++)
        {
            heads[i] = new TextBlock
            {
                Text = titles[i],
                FontWeight = FontWeight.SemiBold,
                TextAlignment = right[i] ? TextAlignment.Right : TextAlignment.Left,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 5),
            };
            Control head = heads[i];
            if (sortable)
            {
                int column = i;
                var button = new Button
                {
                    Content = heads[i],
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                button.Click += (_, _) => HeadClicked?.Invoke(column);
                head = button;
            }
            SetColumn(head, i + (checks ? 1 : 0));
            header.Children.Add(head);
        }
        var top = new Border
        {
            Child = header,
            Background = Look.Soft, CornerRadius = new CornerRadius(6, 6, 0, 0),
            BorderBrush = Look.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        inner.Children.Add(top);
        SetRow(List, 1);
        List.Background = Look.Surface;
        List.BorderBrush = Look.Line;
        List.BorderThickness = new Thickness(1, 0, 1, 1);
        inner.Children.Add(List);
    }

    const double RowInset = 5, CheckWidth = 28, PathMinWidth = 148;

    Grid Line()
    {
        var grid = new Grid();
        if (checks) grid.ColumnDefinitions.Add(new ColumnDefinition(CheckWidth, GridUnitType.Pixel));
        for (int i = 0; i < widths.Length; i++)
            grid.ColumnDefinitions.Add(i == 0
                ? new ColumnDefinition(new GridLength(1, GridUnitType.Star)) { MinWidth = PathMinWidth }
                : new ColumnDefinition(widths[i], GridUnitType.Pixel));
        return grid;
    }

    public IReadOnlyList<TableRow> Rows => rows;

    public IEnumerable<TableRow> Checked => rows.Where(r => r.Checked);

    public List<TableRow> Selected => List.SelectedItems?.OfType<Grid>().Select(g => (TableRow)g.Tag!).ToList() ?? [];

    public void SetHead(int column, string text) => heads[column].Text = text;

    public TableRow Add(object tag, string[] cells, bool isChecked = false, IBrush? color = null)
    {
        Grid line = Line();
        CheckBox? check = null;
        if (checks)
        {
            check = new CheckBox { IsChecked = isChecked, MinHeight = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            check.IsCheckedChanged += (_, _) => CheckChanged?.Invoke();
            line.Children.Add(check);
        }
        var texts = new TextBlock[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            texts[i] = new TextBlock
            {
                Text = cells[i],
                TextAlignment = right[i] ? TextAlignment.Right : TextAlignment.Left,
                TextWrapping = i == 0 ? TextWrapping.NoWrap : TextWrapping.Wrap,
                TextTrimming = i == 0 ? TextTrimming.PrefixCharacterEllipsis : TextTrimming.None,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 2),
            };
            if (color != null && i == cells.Length - 1) texts[i].Foreground = color;
            ToolTip.SetTip(texts[i], cells[i]);
            SetColumn(texts[i], i + (checks ? 1 : 0));
            line.Children.Add(texts[i]);
        }
        var row = new TableRow(tag, line, texts, check);
        line.Tag = row;
        rows.Add(row);
        List.Items.Add(line);
        return row;
    }

    public void Remove(TableRow row)
    {
        rows.Remove(row);
        List.Items.Remove(row.View);
    }

    public void Clear()
    {
        rows.Clear();
        List.Items.Clear();
    }
}

sealed class TableRow(object tag, Grid view, TextBlock[] cells, CheckBox? check)
{
    public object Tag { get; } = tag;
    public Grid View { get; } = view;

    public string this[int column]
    {
        get => cells[column].Text ?? "";
        set
        {
            cells[column].Text = value;
            ToolTip.SetTip(cells[column], value);
        }
    }

    public bool CheckEnabled
    {
        set { if (check != null) check.IsEnabled = value; }
    }

    public bool Checked
    {
        get => check?.IsChecked == true;
        set
        {
            if (check != null) check.IsChecked = value;
        }
    }
}

/// <summary>One row per disk: name, a bar of how full it is, free and total space.</summary>
sealed class DiskPanel : StackPanel
{
    public const int RowHeight = 30;
    static IBrush Back => Look.BarBack;
    static IBrush Blue => Look.Accent;
    static readonly IBrush Amber = new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x1E));
    static readonly IBrush Red = new SolidColorBrush(Color.FromRgb(0xD6, 0x45, 0x45));
    static IBrush Dark => Look.BarText;

    string[] preferred = [];
    public void Prioritize(IEnumerable<string> paths)
    {
        string[] volumes = SelectionPreview.Volumes(paths);
        if (preferred.SequenceEqual(volumes, Platform.Paths)) return;
        preferred = volumes;
        if (!IsLoaded) return;
        Reload();
        if (this.FindAncestorOfType<ScrollViewer>() is { } strip) strip.Offset = default;
    }

    public void Reload()
    {
        Children.Clear();
        foreach (var (name, total, free) in Platform.Disks(preferred)) Children.Add(Row(name, total, free));
    }

    static Control Row(string name, long total, long free)
    {
        double used = total > 0 ? Math.Clamp(1.0 - (double)free / total, 0, 1) : 0;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*,104,218"), Height = RowHeight };
        var label = new TextBlock
        {
            Text = name,
            FontWeight = FontWeight.Bold,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(label, name);
        grid.Children.Add(label);

        var fill = new Grid();
        fill.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(used, GridUnitType.Star)));
        fill.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1 - used, GridUnitType.Star)));
        fill.Children.Add(new Border
        {
            Background = used >= 0.95 ? Red : used >= 0.85 ? Amber : Blue,
            CornerRadius = new CornerRadius(8),
        });
        var percent = new TextBlock
        {
            Text = L.F("{0} dolu", Fmt.Pct(used * 100)),
            Foreground = Dark,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(percent, 2);
        grid.Children.Add(percent);
        var bar = new Border
        {
            Background = Back,
            CornerRadius = new CornerRadius(8),
            Height = 10,
            ClipToBounds = true,
            Child = fill,
        };
        Grid.SetColumn(bar, 1);
        grid.Children.Add(bar);

        var info = new TextBlock
        {
            Text = L.F("{0} boş · {1}", Fmt.Bytes(free), Fmt.Bytes(total)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(info, 3);
        grid.Children.Add(info);
        return grid;
    }
}

/// <summary>The message boxes Windows has and Avalonia leaves to the program.</summary>
static class Dialog
{
    public static Task Tell(Window owner, string text) => Show(owner, text, ask: false);

    public static Task<bool> Ask(Window owner, string text) => Show(owner, text, ask: true);

    static Task<bool> Show(Window owner, string text, bool ask)
    {
        var box = new Window
        {
            Title = "RomRedux",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var yes = new Button { Content = ask ? L.T("Evet") : L.T("Tamam"), IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        yes.Click += (_, _) => box.Close(true);
        buttons.Children.Add(yes);
        if (ask)
        {
            var no = new Button { Content = L.T("Hayır"), IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            no.Click += (_, _) => box.Close(false);
            buttons.Children.Add(no);
        }
        var message = new ScrollViewer
        {
            MaxHeight = Math.Clamp(owner.ClientSize.Height - 160, 160, 540),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 },
        };
        box.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                message,
                buttons,
            },
        };
        return box.ShowDialog<bool>(owner);
    }
}
