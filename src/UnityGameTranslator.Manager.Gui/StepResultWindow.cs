using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Extraction;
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
        // the first column (a place) and the last ones (words) are the wide ones; a column added to a result takes a share of its own, never the room of the place
        string widths = columns.Count == 1 ? "*" : columns.Count == 2 ? "*,*" : columns.Count == 3 ? "3*,*,*" : columns.Count == 4 ? "3*,*,*,3*" : "3*,*,*,3*" + string.Concat(Enumerable.Repeat(",3*", columns.Count - 4));
        // 🔴 Called with NO row when a recycled row is emptied (scrolling, a new source): the data type says so (`?`), and a row that is not there draws nothing. It was read as a row and killed the process
        // on the first scroll of a long result (2026-11-15; the same at the game picker, 2026-10-05, and the dropdown rows). TemplateNullChecks holds every template of the window to it.
        _list.ItemTemplate = new FuncDataTemplate<IReadOnlyList<string>?>((row, _) =>
        {
            if (row is null) return new Panel();
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions(widths), Margin = new Thickness(0, 2) };
            for (int i = 0; i < columns.Count && i < row.Count; i++)
            {
                var cell = new TextBlock { Text = row[i], FontSize = 12, Margin = new Thickness(0, 0, 12, 0), Foreground = Brush("TextPrimary") };
                if (wrap) cell.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
                else cell.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(cell, row[i]);
                Grid.SetColumn(cell, i);
                line.Children.Add(cell);
            }

            return line;
        });

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions(widths), Margin = new Thickness(12, 0, 12, 4) };
        for (int i = 0; i < columns.Count; i++)
        {
            var name = new TextBlock { Text = columns[i], FontSize = 11, Foreground = Brush("TextMuted") };
            Grid.SetColumn(name, i);
            head.Children.Add(name);
        }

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
