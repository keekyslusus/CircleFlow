namespace CircleToSearch.Capture;

using System.Windows;
using System.Windows.Media;

public static class SelectionOverlayTransitions
{
    private static readonly TimeSpan RevealDuration = TimeSpan.FromMilliseconds(150);

    public static Geometry BuildRevealGeometry(Size size, IReadOnlyList<Point> polygon)
    {
        var geometry = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var context = geometry.Open())
        {
            context.BeginFigure(
                new Point(-SelectionOverlayVisualFactory.RevealBleed, -SelectionOverlayVisualFactory.RevealBleed),
                true,
                true);
            context.PolyLineTo(
                [
                    new Point(
                        size.Width + SelectionOverlayVisualFactory.RevealBleed,
                        -SelectionOverlayVisualFactory.RevealBleed),
                    new Point(
                        size.Width + SelectionOverlayVisualFactory.RevealBleed,
                        size.Height + SelectionOverlayVisualFactory.RevealBleed),
                    new Point(
                        -SelectionOverlayVisualFactory.RevealBleed,
                        size.Height + SelectionOverlayVisualFactory.RevealBleed),
                ],
                true,
                true);
            if (polygon.Count >= 2)
            {
                var rest = new Point[polygon.Count - 1];
                for (var i = 1; i < polygon.Count; i++) rest[i - 1] = polygon[i];
                context.BeginFigure(polygon[0], true, true);
                context.PolyLineTo(rest, true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    public static Geometry BuildPolygonGeometry(IReadOnlyList<Point> polygon)
    {
        if (polygon.Count < 2) return Geometry.Empty;
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = geometry.Open())
        {
            var rest = new Point[polygon.Count - 1];
            for (var i = 1; i < polygon.Count; i++) rest[i - 1] = polygon[i];
            context.BeginFigure(polygon[0], true, true);
            context.PolyLineTo(rest, true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    public static Geometry BuildSelectionFrameGeometry(Rect rect)
    {
        var geometry = new RectangleGeometry(
            rect,
            SelectionOverlayVisualFactory.FrameCornerRadius,
            SelectionOverlayVisualFactory.FrameCornerRadius);
        geometry.Freeze();
        return geometry;
    }

    internal static void UpdateLiveSelectionFrame(SelectionOverlayVisual visual, Rect rect)
    {
        var displayRect = new Rect(
            rect.Left,
            rect.Top,
            Math.Max(1, rect.Width),
            Math.Max(1, rect.Height));
        if (visual.SelectionFrame.Data is not RectangleGeometry existing || !AreSameRect(existing.Rect, displayRect))
            visual.SelectionFrame.Data = BuildSelectionFrameGeometry(displayRect);
        if (visual.SelectionFrame.HasAnimatedProperties || visual.SelectionFrame.Opacity < 0.999)
        {
            visual.SelectionFrame.BeginAnimation(UIElement.OpacityProperty, null);
            visual.SelectionFrame.Opacity = 1;
        }
        if (visual.SelectionFrame.Effect is SelectionGlowEffect glow)
        {
            glow.ResetFade();
            glow.SetSelection(displayRect);
            glow.EnsureAnimating();
        }
    }

    public static void BeginSelectionReveal(
        SelectionOverlayVisual visual,
        Geometry revealGeometry,
        Geometry frameGeometry)
    {
        var frameAlreadyVisible = visual.SelectionFrame.Opacity >= 0.99;
        var rect = frameGeometry is RectangleGeometry rectangle
            ? rectangle.Rect
            : frameGeometry.Bounds;
        visual.DimRect.Data = revealGeometry;
        var keptExisting = frameAlreadyVisible &&
                           visual.SelectionFrame.Data is RectangleGeometry existing &&
                           AreSameRect(existing.Rect, rect);
        if (!keptExisting)
            visual.SelectionFrame.Data = frameGeometry;
        var effectiveRect = keptExisting && visual.SelectionFrame.Data is RectangleGeometry preserved
            ? preserved.Rect
            : rect;
        if (visual.SelectionFrame.Effect is SelectionGlowEffect glow)
        {
            glow.ResetFade();
            glow.SetSelection(effectiveRect);
            glow.EnsureAnimating();
        }
        if (!OverlayVisualResources.AnimationsEnabled())
        {
            visual.Dim.Opacity = 0;
            visual.Sheen.Opacity = 0;
            visual.Halo.Opacity = 0;
            visual.Accent.Opacity = 0;
            visual.DimRect.Opacity = 1;
            visual.SelectionFrame.Opacity = 1;
            return;
        }

        // After a live rectangular drag, Dim and DimRect carry the exact same cutout and fill; swapping them
        // atomically avoids the 1-frame alpha dip of crossfading two identical blurred dim layers.
        if (frameAlreadyVisible)
        {
            visual.Dim.BeginAnimation(UIElement.OpacityProperty, null);
            visual.Dim.Opacity = 0;
            visual.DimRect.BeginAnimation(UIElement.OpacityProperty, null);
            visual.DimRect.Opacity = 1;
            visual.Sheen.BeginAnimation(UIElement.OpacityProperty, null);
            visual.Sheen.Opacity = 0;
            visual.Halo.BeginAnimation(UIElement.OpacityProperty, null);
            visual.Halo.Opacity = 0;
            visual.Accent.BeginAnimation(UIElement.OpacityProperty, null);
            visual.Accent.Opacity = 0;
            return;
        }

        visual.Dim.BeginAnimation(UIElement.OpacityProperty, OverlayVisualResources.Animate(1, 0, RevealDuration));
        visual.Sheen.BeginAnimation(UIElement.OpacityProperty, OverlayVisualResources.Animate(1, 0, RevealDuration));
        visual.Halo.BeginAnimation(UIElement.OpacityProperty, OverlayVisualResources.Animate(1, 0, RevealDuration));
        visual.Accent.BeginAnimation(UIElement.OpacityProperty, OverlayVisualResources.Animate(1, 0, RevealDuration));
        visual.DimRect.BeginAnimation(UIElement.OpacityProperty, OverlayVisualResources.Animate(0, 1, RevealDuration));
        visual.SelectionFrame.BeginAnimation(UIElement.OpacityProperty, OverlayVisualResources.Animate(0, 1, RevealDuration));
    }

    private static bool AreSameRect(Rect a, Rect b) =>
        Math.Abs(a.X - b.X) <= 0.01 &&
        Math.Abs(a.Y - b.Y) <= 0.01 &&
        Math.Abs(a.Width - b.Width) <= 0.01 &&
        Math.Abs(a.Height - b.Height) <= 0.01;

    internal static void BeginSelectionFrameFadeOut(
        SelectionOverlayVisual visual,
        TimeSpan duration,
        Action? completed = null)
    {
        if (visual.SelectionFrame.Effect is SelectionGlowEffect glow && visual.SelectionFrame.Opacity > 0.001)
        {
            glow.BeginFadeOut(duration, () =>
            {
                visual.SelectionFrame.BeginAnimation(UIElement.OpacityProperty, null);
                visual.SelectionFrame.Opacity = 0;
                completed?.Invoke();
            });
            return;
        }

        if (!OverlayVisualResources.AnimationsEnabled() || visual.SelectionFrame.Opacity <= 0.001)
        {
            visual.SelectionFrame.BeginAnimation(UIElement.OpacityProperty, null);
            visual.SelectionFrame.Opacity = 0;
            StopSelectionGlow(visual);
            completed?.Invoke();
            return;
        }

        var fade = OverlayVisualResources.Animate(visual.SelectionFrame.Opacity, 0, duration);
        fade.Completed += (_, _) => completed?.Invoke();
        visual.SelectionFrame.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    internal static void StopSelectionGlow(SelectionOverlayVisual visual, bool clearSelection = false)
    {
        if (visual.SelectionFrame.Effect is not SelectionGlowEffect glow) return;
        glow.ResetFade();
        glow.StopAnimation();
        if (clearSelection) glow.SetSelection(Rect.Empty);
    }
}
