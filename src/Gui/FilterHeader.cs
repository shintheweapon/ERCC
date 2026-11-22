using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>A value in a filter's tick list: what it stands for, and its label in the window's language.</summary>
sealed record FilterValue(object Id, string Label);

/// <summary>
/// A column header with a filter, like Excel's: the title and a funnel button that is highlighted while the filter is
/// on. The funnel opens a drop-down with either a tick list (Select all, a search over the list, OK and Clear) or a
/// search box that applies 300 ms after typing stops.
/// </summary>
sealed class FilterHeader : DockPanel
{
    readonly TextBlock title = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly ToggleButton funnel;
    readonly Popup popup = new() { StaysOpen = false, Placement = PlacementMode.Bottom, AllowsTransparency = true };
    readonly Func<CultureInfo> culture;
    readonly Func<IReadOnlyList<FilterValue>>? values;
    readonly Func<IReadOnlyCollection<object>?>? currentList;
    readonly Action<IReadOnlyCollection<object>?>? applyList;
    readonly Func<string>? currentText;
    readonly Action<string>? applyText;
    readonly Func<bool> isActive;

    FilterHeader(Func<CultureInfo> culture, Func<bool> isActive)
    {
        this.culture = culture;
        this.isActive = isActive;
        funnel = new ToggleButton
        {
            Content = new TextBlock { Text = "", FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"), FontSize = 12 },
            Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(6, 0, 0, 0),
            MinWidth = 0,
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
        };
        funnel.Click += (_, _) => Open();
        popup.PlacementTarget = funnel;
        popup.Closed += (_, _) => ShowState();
        SetDock(funnel, Dock.Right);
        Children.Add(funnel);
        Children.Add(title);
        Children.Add(popup);
        ShowState();
    }

    /// <summary>A header whose drop-down is a tick list of the given values.</summary>
    public static FilterHeader ForList(Func<CultureInfo> culture, Func<IReadOnlyList<FilterValue>> values,
        Func<IReadOnlyCollection<object>?> current, Action<IReadOnlyCollection<object>?> apply) =>
        new(culture, () => current() != null) { Values = values, CurrentList = current, ApplyList = apply };

    /// <summary>A header whose drop-down is a search box.</summary>
    public static FilterHeader ForText(Func<CultureInfo> culture, Func<string> current, Action<string> apply) =>
        new(culture, () => current().Length > 0) { CurrentText = current, ApplyText = apply };

    Func<IReadOnlyList<FilterValue>>? Values { init => values = value; }

    Func<IReadOnlyCollection<object>?>? CurrentList { init => currentList = value; }

    Action<IReadOnlyCollection<object>?>? ApplyList { init => applyList = value; }

    Func<string>? CurrentText { init => currentText = value; }

    Action<string>? ApplyText { init => applyText = value; }

    /// <summary>The column's title.</summary>
    public string Title
    {
        get => title.Text;
        set => title.Text = value;
    }

    /// <summary>Whether the funnel shows the filter as on.</summary>
    internal bool ShowsActive => funnel.IsChecked == true;

    internal Popup DropDown => popup;

    /// <summary>The title's text block and the funnel, so a test can check the title fits beside the funnel.</summary>
    internal (TextBlock Title, ToggleButton Funnel) Parts => (title, funnel);

    /// <summary>Shows the funnel as on or off, from the filter itself.</summary>
    public void ShowState()
    {
        bool on = isActive();
        funnel.IsChecked = on;
        funnel.Opacity = on ? 1 : 0.55;
    }

    /// <summary>Opens the drop-down, built afresh in the window's language with the values present now.</summary>
    internal void Open()
    {
        popup.Child = new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            MinWidth = 220,
            Child = values != null ? ListContent() : TextContent(),
        };
        ((Border)popup.Child).SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        ((Border)popup.Child).SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        popup.IsOpen = true;
        ShowState();
    }

    string Text(string key) => Strings.Get(key, culture());

    UIElement ListContent()
    {
        var current = currentList!();
        var boxes = values!().Select(v => new CheckBox
        {
            Content = v.Label,
            Tag = v.Id,
            IsChecked = current is null || current.Contains(v.Id),
            Margin = new Thickness(0, 2, 0, 2),
        }).ToList();
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        var all = new CheckBox { Content = Text("gui.filter.select_all"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        bool syncing = false;
        void SyncAll()
        {
            syncing = true;
            var shown = boxes.Where(b => b.Visibility == Visibility.Visible).ToList();
            all.IsChecked = shown.All(b => b.IsChecked == true) ? true : shown.Any(b => b.IsChecked == true) ? null : false;
            syncing = false;
        }
        foreach (var box in boxes)
            box.Click += (_, _) => SyncAll();
        all.Click += (_, _) =>
        {
            if (syncing)
                return;
            bool on = all.IsChecked == true;
            foreach (var box in boxes.Where(b => b.Visibility == Visibility.Visible))
                box.IsChecked = on;
            SyncAll();
        };
        search.TextChanged += (_, _) =>
        {
            foreach (var box in boxes)
                box.Visibility = ((string)box.Content).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Visible : Visibility.Collapsed;
            SyncAll();
        };
        SyncAll();
        var list = new StackPanel();
        foreach (var box in boxes)
            list.Children.Add(box);
        var ok = new Button { Content = Text("gui.ok"), MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            var ticked = boxes.Where(b => b.IsChecked == true).Select(b => b.Tag!).ToList();
            applyList!(ticked.Count == boxes.Count ? null : ticked);
            popup.IsOpen = false;
        };
        var clear = new Button { Content = Text("gui.filter.clear_one"), MinWidth = 80 };
        clear.Click += (_, _) =>
        {
            applyList!(null);
            popup.IsOpen = false;
        };
        var panel = new StackPanel();
        panel.Children.Add(search);
        panel.Children.Add(all);
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(Buttons(ok, clear));
        search.Loaded += (_, _) => search.Focus();
        return panel;
    }

    UIElement TextContent()
    {
        var box = new TextBox { Text = currentText!(), MinWidth = 200, Margin = new Thickness(0, 0, 0, 8) };
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            applyText!(box.Text);
            ShowState();
        };
        box.TextChanged += (_, _) =>
        {
            wait.Stop();
            wait.Start();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                wait.Stop();
                applyText!(box.Text);
                popup.IsOpen = false;
            }
        };
        var clear = new Button { Content = Text("gui.filter.clear_one"), MinWidth = 80 };
        clear.Click += (_, _) =>
        {
            wait.Stop();
            box.Text = "";
            applyText!("");
            popup.IsOpen = false;
        };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = Text("gui.filter.search"), Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(box);
        panel.Children.Add(Buttons(clear));
        box.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return panel;
    }

    static UIElement Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var button in buttons)
            row.Children.Add(button);
        return row;
    }
}
