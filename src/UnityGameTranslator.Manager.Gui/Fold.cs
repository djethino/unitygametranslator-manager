using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// The body of a folded block: it takes its child's height times <see cref="Progress"/>, so a block
/// opens and closes instead of appearing and vanishing.
///
/// ⚠ **Why a panel of its own.** A height cannot be animated towards "as tall as the content": the
/// animator needs two numbers and the second one is not known before a layout pass. Measuring the
/// child at its natural height and handing back a share of it gives the animator a plain number
/// between 0 and 1, whatever the content turns out to be, and keeps following the content when it
/// changes height while open.
///
/// ⚠ **It only moves for a press.** The transition is added once the block is on screen, so a block
/// that is built already open (a page drawn again in place) is simply open: nobody asked for
/// anything, nothing should move (the rule <see cref="Motion"/> states).
/// </summary>
public sealed class Fold : Decorator
{
    /// <summary>How long a block takes to open or close. The same order as <see cref="Motion.Arrive"/>.</summary>
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(160);

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<Fold, double>(nameof(Progress));

    static Fold()
    {
        AffectsMeasure<Fold>(ProgressProperty);
        ClipToBoundsProperty.OverrideDefaultValue<Fold>(true);
    }

    /// <summary>0 is closed, 1 is open.</summary>
    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ProgressProperty || change.Property == ChildProperty) Show();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        Transitions ??= new Transitions
        {
            new DoubleTransition { Property = ProgressProperty, Duration = Duration, Easing = new CubicEaseOut() },
        };
    }

    /// <summary>
    /// A closed block holds nothing a key can reach, and its content fades with its height.
    /// </summary>
    private void Show()
    {
        if (Child is not { } child) return;

        var progress = Math.Clamp(Progress, 0, 1);

        child.IsVisible = progress > 0;
        child.Opacity = progress;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { IsVisible: true } child) return default;

        child.Measure(availableSize.WithHeight(double.PositiveInfinity));

        return new Size(child.DesiredSize.Width, child.DesiredSize.Height * Math.Clamp(Progress, 0, 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // At its own height, from the top: the block uncovers its content rather than squeezing it.
        Child?.Arrange(new Rect(0, 0, finalSize.Width, Child.DesiredSize.Height));

        return finalSize;
    }
}
