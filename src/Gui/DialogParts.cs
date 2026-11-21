using System.Windows;
using System.Windows.Controls;

namespace ERConventionChecker.Gui;

/// <summary>
/// The pieces the map dialogs draw with (moved out of <see cref="MapFixDialog"/> in 5c part 4, so the Save as DDS
/// dialog draws the same way): ticks and choices with a second, quieter line; notes in the band's colours; headings;
/// file lines and their items; and the texts a panel shows, for tests.
/// </summary>
static class DialogParts
{
    /// <summary>A tick, off, with its label and an optional quieter line under it; <paramref name="changed"/> runs on every change.</summary>
    public static CheckBox Box(string text, string sub, Action changed)
    {
        var content = new StackPanel();
        // TextBlocks, not strings: a string content reads its first underscore as an access key.
        content.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        if (sub.Length > 0)
        {
            // A reference, not a lookup: the theme's brushes are there only once the theme is applied.
            var line = new TextBlock { Text = sub, TextWrapping = TextWrapping.Wrap };
            line.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            content.Children.Add(line);
        }
        var box = new CheckBox { Content = content, Margin = new Thickness(0, 2, 0, 2) };
        box.Checked += (_, _) => changed();
        box.Unchecked += (_, _) => changed();
        return box;
    }

    /// <summary>One choice of a group, indented; <paramref name="changed"/> runs when it is chosen.</summary>
    public static RadioButton Radio(string text, string group, Action changed)
    {
        var radio = new RadioButton { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, GroupName = group, Margin = new Thickness(16, 2, 0, 2) };
        radio.Checked += (_, _) => changed();
        return radio;
    }

    /// <summary>A tick or radio's label, as shown (its first line).</summary>
    public static string Label(ContentControl control) => control.Content switch
    {
        TextBlock block => block.Text,
        StackPanel { Children: [TextBlock first, ..] } => first.Text,
        _ => "",
    };

    /// <summary>A heading with a button at its right (Tick all).</summary>
    public static DockPanel HeadingWith(string text, Button button)
    {
        button.Margin = new Thickness(8, 0, 0, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        var heading = new DockPanel { Margin = new Thickness(0, 12, 0, 4) };
        DockPanel.SetDock(button, Dock.Right);
        heading.Children.Add(button);
        heading.Children.Add(Heading(text, 0));
        return heading;
    }

    /// <summary>A warning note in the band's colours, its text above its "Don't show this again" tick.</summary>
    public static Border Note(TextBlock text, CheckBox dontShow)
    {
        text.SetResourceReference(TextBlock.ForegroundProperty, "Band.Fore");
        var panel = new StackPanel();
        panel.Children.Add(text);
        dontShow.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(dontShow);
        var border = new Border { Child = panel, Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 12, 0, 0) };
        border.SetResourceReference(Border.BackgroundProperty, "Band.Back");
        return border;
    }

    public static TextBlock Wrapped() => new() { TextWrapping = TextWrapping.Wrap };

    /// <summary>The output format in force, as the settings lines name it (BC7 with its encoder).</summary>
    public static string FormatName(Core.Maps.MapWriteOptions options, System.Globalization.CultureInfo culture) =>
        options.Format == Core.Maps.MapWriteOptions.Bc7
            ? Core.Output.Text.Fill(Core.Output.Text.Get("gui.mapfix.format_bc7", culture), new Dictionary<string, object> { ["encoder"] = options.Bc7Encoder.ToUpperInvariant() })
            : Core.Output.Text.Get("gui.mapfix.format_rgba32", culture);

    /// <summary>Fills a part: its heading, then each line (a file's line unindented, its items indented); nothing when there are no lines.</summary>
    public static void Part(StackPanel panel, string heading, IReadOnlyList<string> lines)
    {
        panel.Children.Clear();
        if (lines.Count == 0)
            return;
        panel.Children.Add(Heading(heading));
        foreach (var line in lines)
            panel.Children.Add(Line(line.TrimStart(), file: !line.StartsWith(' ')));
    }

    /// <summary>A file's line (semibold) or one of its items (indented).</summary>
    public static TextBlock Line(string text, bool file) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(file ? 0 : 16, file ? 4 : 1, 0, 1),
        FontWeight = file ? FontWeights.SemiBold : FontWeights.Normal,
    };

    public static TextBlock Heading(string text, double top = 12) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        FontSize = 15,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, top, 0, 4),
    };

    /// <summary>The texts shown in a panel, in order: lines, headings, tick and radio labels.</summary>
    public static IReadOnlyList<string> Texts(Panel panel) => panel.Children.Cast<UIElement>().SelectMany(child => child switch
    {
        TextBlock block => new[] { block.Text },
        DockPanel dock => dock.Children.OfType<TextBlock>().Select(t => t.Text),
        ContentControl control => new[] { Label(control) },
        _ => Array.Empty<string>(),
    }).ToList();
}
