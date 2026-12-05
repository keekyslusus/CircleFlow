namespace CircleToSearch.Capture;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CircleToSearch.Ui;

internal static class SelectionOverlayVisualFactory
{
    private const double HaloThickness = 12;
    private const double HaloBlurRadius = 8;
    private const double AccentThickness = 2.5;
    private const double DimBlurRadius = 28;
    private const double SheenBlurRadius = 14;
    // The dim is one translucent color with soft edges, which half resolution renders the same at a quarter of the
    // cost; at full resolution its full-screen blur, redrawn on every lasso or zoom frame, misses frames at 4K.
    private const double DimCacheScale = 0.5;
    internal const double RevealBleed = 96;
    internal const double FrameCornerRadius = 14;

    internal static SelectionOverlayVisual Create(BitmapSource? frame, Size size, Color accentColor)
    {
        var screenshot = new Image { Source = frame, Stretch = Stretch.Fill, IsHitTestVisible = false };
        var dim = new Path
        {
            Fill = OverlayVisualResources.Frozen(PluginPalette.SelectionFrameDim),
            Data = SelectionOverlayTransitions.BuildRevealGeometry(size, []),
            IsHitTestVisible = false,
        };
        if (OverlayVisualResources.HardwareEffectsEnabled())
            dim.Effect = new BlurEffect { Radius = DimBlurRadius };

        var dimRect = new Path
        {
            Fill = OverlayVisualResources.Frozen(PluginPalette.SelectionFrameDim),
            Data = Geometry.Empty,
            Opacity = 0,
            IsHitTestVisible = false,
        };
        if (OverlayVisualResources.HardwareEffectsEnabled())
            dimRect.Effect = new BlurEffect { Radius = DimBlurRadius };

        var sheen = new Path
        {
            Fill = OverlayVisualResources.Frozen(PluginPalette.SelectionSheen),
            Data = Geometry.Empty,
            IsHitTestVisible = false,
        };
        if (OverlayVisualResources.HardwareEffectsEnabled())
            sheen.Effect = new BlurEffect { Radius = SheenBlurRadius };

        var hardwareEffects = OverlayVisualResources.HardwareEffectsEnabled();
        var shaderEffects = hardwareEffects && RenderCapability.IsPixelShaderVersionSupported(3, 0);
        var halo = new Polyline
        {
            Stroke = OverlayVisualResources.Frozen(PluginPalette.SelectionHalo),
            StrokeThickness = HaloThickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
            Effect = hardwareEffects ? new BlurEffect { Radius = HaloBlurRadius } : null,
        };

        var accent = new Polyline
        {
            Stroke = OverlayVisualResources.Frozen(accentColor),
            StrokeThickness = AccentThickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        // A non-zero alpha fill keeps WPF from culling the Path bounds so the ShaderEffect runs;
        // the shader outputs its own premultiplied glow and discards the input pixel.
        var selectionFrame = new Path
        {
            Fill = OverlayVisualResources.Frozen(shaderEffects ? PluginPalette.SelectionShaderSurface : PluginPalette.Transparent),
            Stroke = shaderEffects ? null : OverlayVisualResources.Frozen(accentColor),
            StrokeThickness = shaderEffects ? 0 : AccentThickness,
            Opacity = 0,
            IsHitTestVisible = false,
            Effect = shaderEffects ? new SelectionGlowEffect(accentColor) : null,
        };
        var inputSurface = new Grid
        {
            Background = OverlayVisualResources.Frozen(PluginPalette.Transparent),
            IsHitTestVisible = true,
        };
        // The cache holds everything inside it, so without this inner clip a zoomed dim, up to eight times the
        // screen, would grow the cache along with it.
        var dimClip = new Grid { IsHitTestVisible = false, ClipToBounds = true };
        dimClip.Children.Add(dim);
        dimClip.Children.Add(dimRect);
        var dimLayer = new Grid { IsHitTestVisible = false };
        dimLayer.Children.Add(dimClip);
        if (dim.Effect is not null) dimLayer.CacheMode = new BitmapCache { RenderAtScale = DimCacheScale };
        var translatedLayer = new Canvas { IsHitTestVisible = false };
        var ink = new Canvas { IsHitTestVisible = false };
        return new SelectionOverlayVisual(
            screenshot, translatedLayer, dim, dimRect, sheen, halo, accent, selectionFrame, inputSurface, dimLayer, ink);
    }
}
