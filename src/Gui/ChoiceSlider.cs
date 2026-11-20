using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ERConventionChecker.Gui;

/// <summary>
/// A slider with one stop per choice: the choice's name beside the heading, and a label under each stop, centred under
/// its tick. Settings has three: the memory limit and texconv's read and write time limits.
/// </summary>
sealed class ChoiceSlider
{
    readonly Slider slider;
    readonly Canvas labels;
    readonly TextBlock shown;
    readonly IReadOnlyList<int> choices;
    readonly Func<int, string> name;

    /// <summary>
    /// Sets up <paramref name="slider"/> with a stop per choice, at the stop of <paramref name="value"/>, or of
    /// <paramref name="fallback"/> when <paramref name="value"/> isn't a choice (as the settings read an unknown value).
    /// <paramref name="name"/> names a choice in the window's current language.
    /// </summary>
    public ChoiceSlider(Slider slider, Canvas labels, TextBlock shown, IReadOnlyList<int> choices, int value, int fallback, Func<int, string> name)
    {
        this.slider = slider;
        this.labels = labels;
        this.shown = shown;
        this.choices = choices;
        this.name = name;
        slider.Minimum = 0;
        slider.Maximum = choices.Count - 1;
        int stop = choices.ToList().IndexOf(value);
        slider.Value = stop >= 0 ? stop : Math.Max(0, choices.ToList().IndexOf(fallback));
        slider.ValueChanged += (_, _) => Show();
        slider.SizeChanged += (_, _) => Place();
    }

    /// <summary>The slider itself.</summary>
    public Slider Control => slider;

    /// <summary>The choice at the slider's stop.</summary>
    public int Value => choices[(int)Math.Round(slider.Value)];

    /// <summary>The name beside the heading: the choice chosen.</summary>
    public string Shown => shown.Text;

    /// <summary>The labels under the stops, in their order.</summary>
    public IReadOnlyList<string> Labels => labels.Children.OfType<TextBlock>().Select(t => t.Text).ToList();

    /// <summary>Where each label sits along the slider: its left and right edges, from the slider's left edge.</summary>
    public IReadOnlyList<(double Left, double Right)> Positions => labels.Children.OfType<TextBlock>()
        .Select(t => (Left: labels.TranslatePoint(new Point(Canvas.GetLeft(t), 0), slider).X, t.ActualWidth))
        .Select(p => (p.Left, p.Left + p.ActualWidth)).ToList();

    /// <summary>Names the chosen stop and every label again, in the window's current language.</summary>
    public void Show()
    {
        shown.Text = name(Value);
        labels.Children.Clear();
        foreach (int choice in choices)
        {
            var label = new TextBlock { Text = name(choice) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            labels.Children.Add(label);
        }
        Place();
    }

    /// <summary>
    /// Centres each label under its tick. The ticks run across the track from half a thumb in from each end, so the
    /// labels are placed from the track's thumb once the slider has its size.
    /// </summary>
    void Place()
    {
        if (slider.Template?.FindName("PART_Track", slider) is not Track { ActualWidth: > 0 } track)
            return;
        double thumb = track.Thumb?.ActualWidth ?? 0;
        double start = track.TranslatePoint(new Point(thumb / 2, 0), labels).X;
        double step = (track.ActualWidth - thumb) / (choices.Count - 1);
        var placed = labels.Children.OfType<TextBlock>().ToList();
        for (int i = 0; i < placed.Count; i++)
        {
            placed[i].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = placed[i].DesiredSize.Width;
            // The end labels stay inside the canvas.
            double left = Math.Clamp(start + i * step - width / 2, 0, Math.Max(0, labels.Width - width));
            Canvas.SetLeft(placed[i], left);
        }
    }
}
