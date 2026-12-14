using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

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
        var inner = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), MinWidth = (checks ? 28 : 0) + PathMinWidth + widths.Skip(1).Sum() + 20 };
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
        header.Margin = new Thickness(4, 0, 0, 0);
        heads = new TextBlock[titles.Length];
        for (int i = 0; i < titles.Length; i++)
        {
            heads[i] = new TextBlock
            {
                Text = titles[i],
                FontWeight = FontWeight.SemiBold,
                TextAlignment = right[i] ? TextAlignment.Right : TextAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis,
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
                    HorizontalContentAlignment = right[i] ? HorizontalAlignment.Right : HorizontalAlignment.Left,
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
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xD9, 0xDE)),
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        inner.Children.Add(top);
        SetRow(List, 1);
        List.BorderBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xD9, 0xDE));
        List.BorderThickness = new Thickness(1, 0, 1, 1);
        inner.Children.Add(List);
    }

    const double PathMinWidth = 200;

    Grid Line()
    {
        var grid = new Grid();
        if (checks) grid.ColumnDefinitions.Add(new ColumnDefinition(28, GridUnitType.Pixel));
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
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 2),
            };
            if (color != null) texts[i].Foreground = color;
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
    static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0xE3, 0xE6, 0xEA));
    static readonly IBrush Blue = new SolidColorBrush(Color.FromRgb(0x2F, 0x7D, 0xE1));
    static readonly IBrush Amber = new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x1E));
    static readonly IBrush Red = new SolidColorBrush(Color.FromRgb(0xD6, 0x45, 0x45));
    static readonly IBrush Dark = new SolidColorBrush(Color.FromRgb(0x30, 0x36, 0x3D));

    public void Reload()
    {
        Children.Clear();
        foreach (var (name, total, free) in Platform.Disks()) Children.Add(Row(name, total, free));
    }

    static Control Row(string name, long total, long free)
    {
        double used = total > 0 ? 1.0 - (double)free / total : 0;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*,230"), Height = 30 };
        grid.Children.Add(new TextBlock
        {
            Text = name,
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var fill = new Grid();
        fill.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(used, 0.001), GridUnitType.Star)));
        fill.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(1 - used, 0.001), GridUnitType.Star)));
        fill.Children.Add(new Border
        {
            Background = used >= 0.95 ? Red : used >= 0.85 ? Amber : Blue,
            CornerRadius = new CornerRadius(8),
            MinWidth = 16,
        });
        var percent = new TextBlock
        {
            Text = L.F("{0} dolu", Fmt.Pct(used * 100)),
            Foreground = used > 0.55 ? Brushes.White : Dark,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumnSpan(percent, 2);
        fill.Children.Add(percent);
        var bar = new Border
        {
            Background = Back,
            CornerRadius = new CornerRadius(8),
            Height = 16,
            ClipToBounds = true,
            Margin = new Thickness(0, 0, 10, 0),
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
        Grid.SetColumn(info, 2);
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
        box.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 },
                buttons,
            },
        };
        return box.ShowDialog<bool>(owner);
    }
}
