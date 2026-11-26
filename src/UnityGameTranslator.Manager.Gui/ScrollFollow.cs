using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// FOLLOWS A RUN DOWN ITS WINDOW while the person leaves the scroll alone (user, 2026-11-26: « quand on n'a pas touché au scroll et qu'on lance Test all, un scroll auto »):
/// each step of a run is brought into view as it starts and as its results come. The moment the person scrolls, the window is theirs again until the next run starts.
///
/// The person's scroll is told from the run's own by the offset moving while no move of ours is under way; a window growing (results added) moves the extent, not the offset.
/// </summary>
internal sealed class ScrollFollow
{
    private ScrollViewer? _scroll;
    private bool _ownMove;
    private bool _takenOver;

    /// <summary>A run starts: the window is followed again, whatever happened in the run before.</summary>
    public void Start(Control inside)
    {
        _takenOver = false;
        Attach(inside);
    }

    /// <summary>Brings <paramref name="target"/> into view, unless the person scrolled since the run started.</summary>
    public void Show(Control target)
    {
        if (_takenOver) return;
        Attach(target);
        // 🔴 after the layout pass: a control just added has no place yet, and brought into view then it stopped short of it (user, 2026-11-26: « il scroll un peu au
        // dessus » of the turning gear). The move is ours until the pass that makes it is over.
        Dispatcher.UIThread.Post(() =>
        {
            if (_takenOver) return;
            _ownMove = true;
            // with some room under it, so the step in hand never sits against the window's bottom edge
            target.BringIntoView(new Avalonia.Rect(0, 0, target.Bounds.Width, target.Bounds.Height + 40));
            Dispatcher.UIThread.Post(() => _ownMove = false, DispatcherPriority.Background);
        }, DispatcherPriority.Background);
    }

    private void Attach(Control control)
    {
        var scroll = control.FindAncestorOfType<ScrollViewer>();
        if (scroll is null || ReferenceEquals(scroll, _scroll)) return;
        if (_scroll is not null) _scroll.ScrollChanged -= Changed;
        _scroll = scroll;
        _scroll.ScrollChanged += Changed;
    }

    private void Changed(object? sender, ScrollChangedEventArgs e)
    {
        if (!_ownMove && e.OffsetDelta.Y != 0) _takenOver = true;
    }
}
