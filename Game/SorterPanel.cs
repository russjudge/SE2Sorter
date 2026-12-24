using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel.Views;
using SE2Core;

namespace SE2Sorter.Game;

/// <summary>
/// The sorter's settings on the terminal's Control page, under the game's own ones for the selected block (name,
/// on/off switch and so on). Shown only while one Conveyor Sorter is the whole selection. Replaces the game's own,
/// unfinished Filter section, which crashes the game (see Hooks.StockFilterPanelPrefix).
/// </summary>
internal sealed class SorterPanel : UserControl
{
    /// <summary>The sorter's block definitions, large and small.</summary>
    private static readonly HashSet<Guid> SorterBlocks = new()
    {
        new Guid("633e6a92-7629-4da5-aa7a-5e42c728be32"),
        new Guid("b80ca429-e79e-4424-ab47-9cb8eab6bf37"),
    };

    private static readonly string[] Kinds = { "All", "Ore", "Material", "Component", "Item", "Consumable", "Ticked" };

    private readonly BlockControlsScreen _screen;
    private readonly TextBlock _flow = Text("", 14, wrap: true), _modeText = Text("", 14, wrap: true), _drainText = Text("", 14, wrap: true),
        _ticked = Text("", 14, FontWeight.SemiBold, wrap: true);
    private readonly Button _mode, _drain, _clear;
    private readonly TextBox _search = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _kinds = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly Dictionary<Guid, (Button Row, string Name)> _rows = new();
    private readonly DispatcherTimer _timer;
    private SorterView? _now;
    private IReadOnlyList<ItemEntry>? _listedFrom;
    private string _filter = "", _kind = "All", _listedFor = "";

    /// <summary>UI thread, as the game builds its view: puts the panel below the list of the block's own settings.</summary>
    public static void AddTo(BlockControlsScreen screen)
    {
        var scroll = (screen.Content as Panel)?.Children.OfType<ScrollViewer>().FirstOrDefault();
        if (scroll?.Content is not Control list)
        {
            Log.Write("The Control page is laid out differently than expected; the sorter's settings can't be shown.");
            return;
        }
        var panel = new SorterPanel(screen);
        if (list is Panel shared && shared.Children.Count > 0 && shared is StackPanel)
        {
            shared.Children.Add(panel); // another plugin (SE2Projector) already wrapped the list
            return;
        }
        scroll.Content = null;
        var both = new StackPanel();
        both.Children.Add(list);
        both.Children.Add(panel);
        scroll.Content = both;
    }

    private SorterPanel(BlockControlsScreen screen)
    {
        _screen = screen;
        IsVisible = false;
        _mode = Button("", () => Send(s => s with { Whitelist = !s.Whitelist }));
        _drain = Button("", () => Send(s => s with { DrainAll = !s.DrainAll }));
        _clear = Button("Untick all", () => Send(s => s with { Items = s.Items.Clear() }));
        foreach (var k in Kinds)
        {
            var b = Button(k, () => { _kind = k; Refresh(); }, small: true);
            _kinds.Children.Add(b);
        }

        var page = new StackPanel { Margin = new Thickness(0, 12, 0, 12), Spacing = 10, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        void Add(params Control[] controls) => page.Children.AddRange(controls);
        Add(Section("Sorter"), _flow);
        Add(Row(Label("Mode"), _mode), _modeText);
        Add(Row(Label("Drain all"), _drain), _drainText);
        Add(Section("Items"), Row(_ticked, _clear), Row(Text("Search", 14), _search), _kinds,
            new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), BorderThickness = new Thickness(1), Padding = new Thickness(6),
                Child = new ScrollViewer { Content = _list, Height = 300, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            },
            Text("Click an item to tick or untick it.", 13, wrap: true));
        Content = page;

        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Hooks.Panel.Run(() => { _filter = _search.Text ?? ""; Refresh(); });
        };
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Hooks.Panel.Run(Refresh));
        _timer.Stop(); // that constructor starts it
        AttachedToVisualTree += (_, _) => { _timer.Start(); Hooks.Panel.Run(Refresh); };
        DetachedFromVisualTree += (_, _) => { _timer.Stop(); SorterBoard.Selected = null; };
    }

    /// <summary>The terminal's id for the selected block if it is a sorter and nothing else is selected.</summary>
    private object? SelectedSorter() =>
        _screen.DataContext is ControlPanelViewModel vm && vm.BlockTerminalSelection is { Count: 1 } picked && picked[0] is ControlPanelEntityViewModel block
        && block.VisualsDetailModel?.BlockDefinition?.Guid is { } def && SorterBlocks.Contains(def) ? block.Model.EntityId : null;

    private void Send(Func<SorterSettings, SorterSettings> change)
    {
        Refresh(); // the selection may just have changed
        if (_now != null)
            SorterBoard.Commands.Enqueue(new SorterCommand(_now.Key, change));
    }

    private void Refresh()
    {
        var selected = SelectedSorter();
        if (!Equals(selected, SorterBoard.Selected))
            SorterBoard.Selected = selected;
        IsVisible = selected != null;
        if (selected == null)
            return;
        _now = SorterBoard.View is { } v && Equals(v.Key, selected) ? v : null;
        IsEnabled = _now != null;
        var s = _now?.Settings ?? SorterSettings.Default;

        _flow.Text = _now == null ? "Waiting for the sorter..."
            : _now.On ? "Items pass one way only: from the sorter's back to its front."
            : "Switched off: the sorter doesn't keep items to one direction and doesn't drain. Switch it on above.";
        SetLabel(_mode, s.Whitelist ? "Whitelist" : "Blacklist");
        _modeText.Text = s.Whitelist ? "Only the ticked items pass." : "Every item passes except the ticked ones.";
        SetLabel(_drain, s.DrainAll ? "On" : "Off");
        _drainText.Text = s.DrainAll
            ? "The sorter pulls the items it lets through from its back side and pushes them out of its front."
            : "Items pass when something else moves them (production, cargo pushing and pulling, you).";

        var items = SorterBoard.Items;
        var names = s.Items.Select(id => items.FirstOrDefault(i => i.Id == id)?.Name ?? "?").OrderBy(n => n).ToList();
        _ticked.Text = names.Count == 0 ? "Nothing ticked." : $"{names.Count} ticked: {string.Join(", ", names.Take(12))}{(names.Count > 12 ? ", ..." : "")}";
        _clear.IsVisible = names.Count > 0;
        foreach (var child in _kinds.Children.OfType<Button>())
            child.Opacity = child.Content is TextBlock t && t.Text == _kind ? 1.0 : 0.55;

        string listKey = $"{_kind}|{_filter}|{(_kind == "Ticked" ? string.Join(",", s.Items) : "")}";
        if (!ReferenceEquals(items, _listedFrom) || listKey != _listedFor)
            List(items, s, listKey);
        foreach (var (id, (row, name)) in _rows)
            SetLabel(row, (s.Items.Contains(id) ? "[x]  " : "[  ]  ") + name);
    }

    private void List(IReadOnlyList<ItemEntry> items, SorterSettings s, string listKey)
    {
        _listedFrom = items;
        _listedFor = listKey;
        _list.Children.Clear();
        _rows.Clear();
        var shown = items.Where(i => (_kind == "All" || _kind == i.Kind || (_kind == "Ticked" && s.Items.Contains(i.Id)))
                                     && (_filter.Length == 0 || i.Name.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)));
        foreach (var item in shown.Take(300))
        {
            var id = item.Id;
            var row = Button(item.Name, () => Send(x => x.Toggle(id)), small: true);
            row.HorizontalAlignment = HorizontalAlignment.Stretch;
            row.HorizontalContentAlignment = HorizontalAlignment.Left;
            _rows[id] = (row, item.Name);
            _list.Children.Add(row);
        }
        if (_rows.Count == 0)
            _list.Children.Add(Text(items.Count == 0 ? "Loading items..." : "No item matches.", 14));
    }

    private static TextBlock Text(string text, double size, FontWeight weight = FontWeight.Normal, bool wrap = false) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    private static TextBlock Label(string text)
    {
        var t = Text(text, 14);
        t.Width = 90;
        return t;
    }

    private static TextBlock Section(string title)
    {
        var t = Text(title.ToUpperInvariant(), 13, FontWeight.Bold);
        t.Margin = new Thickness(0, 10, 0, 0);
        return t;
    }

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Children.AddRange(controls);
        return row;
    }

    private static Button Button(string label, Action onClick, bool small = false)
    {
        var b = new Button
        {
            Content = Text(label, small ? 14 : 15, small ? FontWeight.Normal : FontWeight.SemiBold),
            Padding = small ? new Thickness(10, 3) : new Thickness(16, 7),
            MinWidth = small ? 0 : 120,
        };
        b.Click += (_, _) => Hooks.Panel.Run(onClick);
        return b;
    }

    private static void SetLabel(Button b, string text)
    {
        if (b.Content is TextBlock t && t.Text != text)
            t.Text = text;
    }
}
