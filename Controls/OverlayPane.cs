using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Ironmantle.Controls;

/// <summary>
/// A panel whose contents are a window of the system laid over it, such as a web page or a script's window. That
/// covers anything drawn there, so it is taken out of the way while something else in the window needs the space.
/// </summary>
public abstract class OverlayPane : Border
{
    private bool _masked;
    private bool _covered;

    /// <summary>Out of the way while a panel is dragged, so the drop marks can be seen.</summary>
    public bool Masked
    {
        get => _masked;
        set
        {
            _masked = value;
            Place();
        }
    }

    /// <summary>Something else needs the space.</summary>
    protected bool IsBlocked => _masked || _covered;

    /// <summary>Puts the contents where the panel is, or out of the way.</summary>
    protected abstract void Place();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        base.OnDetachedFromVisualTree(e);
    }

    protected virtual void OnLayoutUpdated(object? sender, EventArgs e)
    {
        var covered = IsCovered();
        if (covered != _covered)
        {
            _covered = covered;
            Place();
        }
    }

    /// <summary>True if the panel list, the login screen or anything else lies over part of the pane.</summary>
    private bool IsCovered()
    {
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top || BoxIn(this, top) is not { } mine)
        {
            return false;
        }

        // Neighbours only touch the edges.
        mine = mine.Deflate(3);
        // Above the window's content are only Avalonia's own layers, which are there all the time.
        var last = (top as ContentControl)?.Content;
        for (Visual at = this; at != last && at.GetVisualParent() is { } parent; at = parent)
        {
            var layers = parent.GetVisualChildren().ToList();
            var own = layers.IndexOf(at);
            if (layers.Where((layer, index) => layer != at && (layer.ZIndex, index).CompareTo((at.ZIndex, own)) > 0)
                .Any(layer => Covers(layer, mine, top)))
            {
                return true;
            }
        }

        return false;
    }

    // A panel with no background is only a place for other things: it covers where they do.
    private static bool Covers(Visual layer, Rect area, Visual top) =>
        layer is InputElement { IsVisible: true, IsHitTestVisible: true } &&
        (layer is Panel { Background: null } holder ? holder.Children.Any(child => Covers(child, area, top)) : BoxIn(layer, top) is { } box && box.Intersects(area));

    private static Rect? BoxIn(Visual visual, Visual top) =>
        visual.TranslatePoint(default, top) is { } corner && visual.Bounds is { Width: > 0, Height: > 0 } bounds ? new Rect(corner, bounds.Size) : null;
}
