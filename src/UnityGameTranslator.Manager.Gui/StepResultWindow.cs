using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// WHAT A STEP LEFT, to be read: rows with their columns, a filter, and above them the state of what is shown (made before another step was run again, or the last good result of a step whose
/// last run failed). Read-only and beside the main window, not over it: a result is judged by looking from it to the settings and back. The one list that scrolls is the rows.
/// </summary>
internal sealed class StepResultWindow : Window
{
    private readonly IReadOnlyList<IReadOnlyList<string>> _rows;
    private readonly Func<IReadOnlyList<string>, bool>? _leftOut;
    private readonly ListBox _list = new();
    private readonly TextBox _filter = new() { Watermark = "Filter" };
    private readonly CheckBox? _onlyLeftOut;
    private readonly TextBlock _count = Note("");

    private const double CellFont = 12, HeadFont = 11;
    /// <summary>The gap between a cell and the next column; the handle of a column sits in it.</summary>
    private const double CellGap = 12, HandleWidth = 9;
    /// <summary>What a row of the list keeps free on each side (the padding of a list row); the names keep the same, so they sit over their columns.</summary>
    private const double RowInset = 12;
    /// <summary>How many of a column's longest lines are measured for its width.</summary>
    private const int Measured = 5;

    private readonly IReadOnlyList<string> _columns;
    /// <summary>The width each column is drawn at now.</summary>
    private readonly double[] _widths;
    /// <summary>The width somebody dragged a column to, for as long as this window is open; none = automatic.</summary>
    private readonly double?[] _set;
    private double[]? _whole, _least;
    private readonly Grid _head;
    private readonly Avalonia.Media.TranslateTransform _headShift = new();
    private readonly HashSet<Grid> _lines = new();

    /// <param name="title">The step's name.</param>
    /// <param name="said">What the person must know before reading: whose result this is, and when; null when nothing needs saying.</param>
    /// <param name="leftOut">When given, which rows are what the step left out: a box at the top shows only those, on by default.</param>
    /// <param name="wrap">Whether a cell wraps over several lines (a text and its translation) or is cut short (a place, with its whole text in a tip).</param>
    public StepResultWindow(string title, string? said, Tone saidTone, PhaseResult result, Func<IReadOnlyList<string>, bool>? leftOut = null, string? leftOutLabel = null, bool wrap = false)
    {
        _rows = result.Rows;
        _leftOut = leftOut;
        Title = title;
        Width = 980;
        Height = 640;
        MinWidth = 360;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("SurfaceBase");

        var columns = result.Columns;
        _columns = columns;
        _widths = new double[columns.Count];
        _set = new double?[columns.Count];
        // 🔴 Called with NO row when a recycled row is emptied (scrolling, a new source): the data type says so (`?`), and a row that is not there draws nothing. It was read as a row and killed the process
        // on the first scroll of a long result (2026-11-15; the same at the game picker, 2026-10-05, and the dropdown rows). TemplateNullChecks holds every template of the window to it.
        _list.ItemTemplate = new FuncDataTemplate<IReadOnlyList<string>?>((row, _) =>
        {
            if (row is null) return new Panel();
            var line = new Grid { ColumnDefinitions = Columns(), Margin = new Thickness(0, 2), HorizontalAlignment = HorizontalAlignment.Left };
            for (int i = 0; i < columns.Count && i < row.Count; i++)
            {
                var cell = new TextBlock { Text = row[i], FontSize = CellFont, Margin = new Thickness(0, 0, CellGap, 0), Foreground = Brush("TextPrimary") };
                if (wrap) cell.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
                else cell.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(cell, row[i]);
                Grid.SetColumn(cell, i);
                line.Children.Add(cell);
            }

            // a row on screen follows the columns as they are dragged; one that left the screen is built again, at the widths of that moment, when it comes back
            line.AttachedToVisualTree += (_, _) => { _lines.Add(line); Apply(line); };
            line.DetachedFromVisualTree += (_, _) => _lines.Remove(line);
            return line;
        });

        // The names sit over the same columns as the rows, and each ends in the handle that sets its column's width. When the columns come to more than the window (one was dragged wide), the rows
        // scroll sideways and the names follow them.
        _head = new Grid { ColumnDefinitions = Columns(), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = _headShift };
        for (int i = 0; i < columns.Count; i++)
        {
            var name = new TextBlock { Text = columns[i], FontSize = HeadFont, Foreground = Brush("TextMuted"), Margin = new Thickness(0, 0, CellGap, 0), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            var cell = new Panel();
            cell.Children.Add(name);
            cell.Children.Add(Handle(i));
            Grid.SetColumn(cell, i);
            _head.Children.Add(cell);
        }

        var head = new Border { ClipToBounds = true, Margin = new Thickness(RowInset, 0, RowInset, 4), Child = _head };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        _list.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<ScrollViewer>("PART_ScrollViewer") is { } scroll) scroll.ScrollChanged += (_, _) => _headShift.X = -scroll.Offset.X;
        };
        _list.SizeChanged += (_, _) => FitColumns();

        var top = new StackPanel { Spacing = 8 };
        if (said is not null) top.Children.Add(Callout(said, saidTone));
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        _filter.Width = 280;
        tools.Children.Add(_filter);
        if (leftOut is not null)
        {
            _onlyLeftOut = new CheckBox { Content = leftOutLabel ?? "Only what was left out", IsChecked = true };
            tools.Children.Add(_onlyLeftOut);
            _onlyLeftOut.IsCheckedChanged += (_, _) => Refill();
        }

        tools.Children.Add(_count);
        top.Children.Add(tools);

        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(20) };
        // 🔴 The table sits on the card surface the other windows' lists sit on (SurfaceCard, its border and corners): the list itself paints nothing, so no colour of the default theme shows
        // (a grey that is in no palette), and the column names are inside the card, over the same columns as the rows
        _list.Background = Avalonia.Media.Brushes.Transparent;
        var table = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(head, 0);
        Grid.SetRow(_list, 1);
        table.Children.Add(head);
        table.Children.Add(_list);
        var card = Card(table);
        card.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(top, 0);
        Grid.SetRow(card, 1);
        Grid.SetRow(close, 2);
        close.Margin = new Thickness(0, 12, 0, 0);
        layout.Children.Add(top);
        layout.Children.Add(card);
        layout.Children.Add(close);
        Content = layout;

        _filter.TextChanged += (_, _) => Refill();
        Refill();
    }

    private ColumnDefinitions Columns()
    {
        var definitions = new ColumnDefinitions();
        foreach (double width in _widths) definitions.Add(new ColumnDefinition(width, GridUnitType.Pixel));
        return definitions;
    }

    private void Apply(Grid grid)
    {
        for (int i = 0; i < _widths.Length && i < grid.ColumnDefinitions.Count; i++) grid.ColumnDefinitions[i].Width = new GridLength(_widths[i], GridUnitType.Pixel);
    }

    /// <summary>
    /// Every column's width, from the room the list has: a column somebody dragged keeps the width it was given, the others are fitted to what they hold in the room that is left
    /// (<see cref="ColumnWidths.Fit"/>). Asked again whenever the list changes size or a handle moves; the filter does not change it (the widths are those of the whole result, so nothing jumps
    /// while typing).
    /// </summary>
    private void FitColumns()
    {
        if (_columns.Count == 0) return;
        MeasureColumns();
        double room = Math.Max(0, _list.Bounds.Width - 2 * RowInset);
        var open = Enumerable.Range(0, _columns.Count).Where(i => _set[i] is null).ToList();
        var fitted = ColumnWidths.Fit(open.Select(i => _whole![i]).ToList(), open.Select(i => _least![i]).ToList(), room - _set.Sum(w => w ?? 0));
        for (int i = 0; i < _columns.Count; i++) _widths[i] = _set[i] ?? fitted[open.IndexOf(i)];
        Apply(_head);
        foreach (var line in _lines) Apply(line);
    }

    /// <summary>
    /// What each column needs for its name, and for its longest content — measured once, in the list's own font, the first time the list has a size (the font is not known before the window is
    /// shown).
    /// </summary>
    private void MeasureColumns()
    {
        if (_whole is not null) return;
        var face = new Avalonia.Media.Typeface(_list.FontFamily);
        double Wide(string text, double size) => new Avalonia.Media.FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, Avalonia.Media.FlowDirection.LeftToRight, face, size, null).WidthIncludingTrailingWhitespace;

        _least = new double[_columns.Count];
        _whole = new double[_columns.Count];
        for (int i = 0; i < _columns.Count; i++)
        {
            _least[i] = Math.Ceiling(Wide(_columns[i], HeadFont)) + CellGap;
            // ⚠ The longest lines by their count of characters, then measured: the count finds them without drawing a hundred thousand cells, and several are kept because the count is not the
            // width (a line of wide characters is shorter in count and longer on screen).
            var longest = new List<string>();
            foreach (var row in _rows)
            {
                if (i >= row.Count) continue;
                foreach (var line in row[i].Split('\n'))
                {
                    if (longest.Count == Measured && line.Length <= longest[^1].Length) continue;
                    longest.Add(line);
                    longest.Sort((a, b) => b.Length.CompareTo(a.Length));
                    if (longest.Count > Measured) longest.RemoveAt(Measured);
                }
            }

            double content = longest.Count == 0 ? 0 : Math.Ceiling(longest.Max(line => Wide(line, CellFont))) + CellGap;
            _whole[i] = Math.Max(_least[i], content);
        }
    }

    /// <summary>The handle at the right end of a column's name: dragged, it sets that column's width; double-clicked, it gives the column back to the automatic width.</summary>
    private Border Handle(int column)
    {
        var handle = new Border
        {
            Width = HandleWidth,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = Avalonia.Media.Brushes.Transparent,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeWestEast),
            Child = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Center, Background = Brush("BorderSubtle") },
        };
        ToolTip.SetTip(handle, "Drag to resize. Double-click for automatic width.");
        bool dragging = false;
        double fromX = 0, fromWidth = 0;
        handle.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                _set[column] = null;
                FitColumns();
                return;
            }

            // measured against the window, which does not move: the handle itself moves with the column, and with the names when the table scrolls sideways
            fromX = e.GetPosition(this).X;
            fromWidth = _widths[column];
            dragging = true;
            e.Pointer.Capture(handle);
        };
        handle.PointerMoved += (_, e) =>
        {
            if (!dragging) return;
            _set[column] = Math.Max(_least![column], fromWidth + e.GetPosition(this).X - fromX);
            FitColumns();
        };
        handle.PointerReleased += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            e.Pointer.Capture(null);
        };
        handle.PointerCaptureLost += (_, _) => dragging = false;
        return handle;
    }

    /// <summary>The rows that pass the filter and the box, in the order the step gave them.</summary>
    private void Refill()
    {
        string needle = UnityGameTranslator.Common.Spaces.TrimSpaces(_filter.Text ?? "");
        bool only = _onlyLeftOut?.IsChecked == true && _leftOut is not null;
        var shown = _rows.Where(r => (!only || _leftOut!(r)) && (needle.Length == 0 || r.Any(c => Names.IndexOf(c, needle) >= 0))).ToList();
        _list.ItemsSource = shown;
        _count.Text = shown.Count == _rows.Count ? Composition.Amount(_rows.Count, "row", "rows") : $"{shown.Count:N0} of {Composition.Amount(_rows.Count, "row", "rows")}";
    }
}
