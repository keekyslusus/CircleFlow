namespace CircleToSearch.Capture;

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using CircleToSearch.Ui;

internal sealed class SelectionGlowEffect : ShaderEffect
{
    private const string ResourceName = "CircleToSearch.Shaders.SelectionGlow.ps";
    internal const double BasePadding = 56;
    private const double InitialPhase = 1.85;
    private const double AnimationSpeed = 0.7;
    private static readonly TimeSpan AnimationCycleDuration = TimeSpan.FromHours(1);
    private static readonly byte[] SharedShaderBytes = LoadShaderBytes();

    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty(nameof(Input), typeof(SelectionGlowEffect), 0);

    public static readonly DependencyProperty BoxSizeProperty =
        DependencyProperty.Register(nameof(BoxSize), typeof(Size), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(new Size(), PixelShaderConstantCallback(0)));

    public static readonly DependencyProperty BoxOriginProperty =
        DependencyProperty.Register(nameof(BoxOrigin), typeof(Point), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(new Point(), PixelShaderConstantCallback(1)));

    public static readonly DependencyProperty PaddingProperty =
        DependencyProperty.Register(nameof(Padding), typeof(double), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(BasePadding, PixelShaderConstantCallback(2)));

    public static readonly DependencyProperty ZoomScaleProperty =
        DependencyProperty.Register(nameof(ZoomScale), typeof(double), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(1.0, PixelShaderConstantCallback(3)));

    public static readonly DependencyProperty TimeProperty =
        DependencyProperty.Register(nameof(Time), typeof(double), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(InitialPhase, PixelShaderConstantCallback(4)));

    public static readonly DependencyProperty AccentColorProperty =
        DependencyProperty.Register(nameof(AccentColor), typeof(Color), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(PluginPalette.SystemAccentFallback, PixelShaderConstantCallback(5)));

    public static readonly DependencyProperty DotTintProperty =
        DependencyProperty.Register(nameof(DotTint), typeof(Color), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(PluginPalette.SystemAccentFallback, PixelShaderConstantCallback(6)));

    public static readonly DependencyProperty FadeProperty =
        DependencyProperty.Register(nameof(Fade), typeof(double), typeof(SelectionGlowEffect),
            new UIPropertyMetadata(1.0, PixelShaderConstantCallback(7)));

    private bool _animating;
    private bool _fadingOut;
    private int _fadeVersion;

    internal SelectionGlowEffect(Color accentColor)
    {
        PixelShader = CreateShader();
        var (accent, dotTint) = DeriveAccentColors(accentColor);
        AccentColor = accent;
        DotTint = dotTint;
        SetZoomScale(1.0);
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(BoxSizeProperty);
        UpdateShaderValue(BoxOriginProperty);
        UpdateShaderValue(PaddingProperty);
        UpdateShaderValue(ZoomScaleProperty);
        UpdateShaderValue(TimeProperty);
        UpdateShaderValue(AccentColorProperty);
        UpdateShaderValue(DotTintProperty);
        UpdateShaderValue(FadeProperty);
    }

    public Brush? Input
    {
        get => (Brush?)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    public Size BoxSize
    {
        get => (Size)GetValue(BoxSizeProperty);
        set => SetValue(BoxSizeProperty, value);
    }

    public Point BoxOrigin
    {
        get => (Point)GetValue(BoxOriginProperty);
        set => SetValue(BoxOriginProperty, value);
    }

    public double Padding
    {
        get => (double)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    public double ZoomScale
    {
        get => (double)GetValue(ZoomScaleProperty);
        set => SetValue(ZoomScaleProperty, value);
    }

    public double Time
    {
        get => (double)GetValue(TimeProperty);
        set => SetValue(TimeProperty, value);
    }

    public Color AccentColor
    {
        get => (Color)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public Color DotTint
    {
        get => (Color)GetValue(DotTintProperty);
        set => SetValue(DotTintProperty, value);
    }

    public double Fade
    {
        get => (double)GetValue(FadeProperty);
        set => SetValue(FadeProperty, value);
    }

    internal void SetSelection(Rect rect)
    {
        if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
        {
            if (BoxSize != new Size()) BoxSize = new Size();
            if (BoxOrigin != new Point()) BoxOrigin = new Point();
            return;
        }

        var origin = new Point(rect.Left + rect.Width * 0.5, rect.Top + rect.Height * 0.5);
        if (Math.Abs(BoxSize.Width - rect.Width) > 0.01 || Math.Abs(BoxSize.Height - rect.Height) > 0.01)
            BoxSize = rect.Size;
        if (Math.Abs(BoxOrigin.X - origin.X) > 0.01 || Math.Abs(BoxOrigin.Y - origin.Y) > 0.01)
            BoxOrigin = origin;
    }

    internal void SetZoomScale(double scale)
    {
        var safeScale = Math.Max(0.01, scale);
        var pad = BasePadding / safeScale;
        ZoomScale = safeScale;
        Padding = pad;
        PaddingLeft = pad;
        PaddingTop = pad;
        PaddingRight = pad;
        PaddingBottom = pad;
    }

    internal void EnsureAnimating()
    {
        if (_animating) return;
        if (!OverlayVisualResources.AnimationsEnabled())
        {
            Time = InitialPhase;
            return;
        }

        _animating = true;
        var animation = new DoubleAnimation(
            InitialPhase,
            InitialPhase + AnimationCycleDuration.TotalSeconds * AnimationSpeed,
            AnimationCycleDuration)
        {
            RepeatBehavior = RepeatBehavior.Forever,
        };
        BeginAnimation(TimeProperty, animation);
    }

    internal void ResetFade()
    {
        if (!_fadingOut && Fade >= 0.999) return;
        _fadingOut = false;
        _fadeVersion++;
        BeginAnimation(FadeProperty, null);
        Fade = 1.0;
    }

    internal void BeginFadeOut(TimeSpan duration, Action? completed = null)
    {
        var version = ++_fadeVersion;
        if (!OverlayVisualResources.AnimationsEnabled())
        {
            _fadingOut = false;
            BeginAnimation(FadeProperty, null);
            Fade = 0.0;
            StopAnimation();
            completed?.Invoke();
            return;
        }

        _fadingOut = true;
        var animation = OverlayVisualResources.Animate(Fade, 0.0, duration);
        animation.Completed += (_, _) =>
        {
            if (_fadeVersion != version) return;
            _fadingOut = false;
            StopAnimation();
            completed?.Invoke();
        };
        BeginAnimation(FadeProperty, animation);
    }

    internal void StopAnimation()
    {
        _animating = false;
        BeginAnimation(TimeProperty, null);
        Time = InitialPhase;
    }

    private static (Color Accent, Color DotTint) DeriveAccentColors(Color accentColor)
    {
        var seed = accentColor.R == 0 && accentColor.G == 0 && accentColor.B == 0
            ? PluginPalette.SystemAccentFallback
            : accentColor;
        var accent = HctColorConverter.Convert(seed, chroma: 46, tone: 80);
        var dotTint = HctColorConverter.Convert(seed, chroma: 18, tone: 94);
        return (accent, dotTint);
    }

    private static byte[] LoadShaderBytes()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded shader resource '{ResourceName}'.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    // Each effect owns its PixelShader so no static DispatcherObject holds an overlay window alive for GC.
    private static PixelShader CreateShader()
    {
        var shader = new PixelShader();
        using var stream = new MemoryStream(SharedShaderBytes, writable: false);
        shader.SetStreamSource(stream);
        shader.Freeze();
        return shader;
    }
}
