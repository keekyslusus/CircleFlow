using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CircleToSearch.Capture;
using CircleToSearch.MusicRecognition;
using CircleToSearch.MusicRecognition.Shazam;
using CircleToSearch.Search;
using CircleToSearch.Ui;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class OverlayVisualCompositionTests
{
    private static readonly SearchProviderDescriptor[] Providers =
    [
        new(SearchProviderIds.GoogleLens, "Google Lens"),
        new(SearchProviderIds.YandexImages, "Yandex Images"),
    ];

    [Fact]
    public void Root_layers_keep_the_overlay_z_order_and_hit_test_boundaries()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(
                null,
                new Size(640, 400),
                32,
                lightTheme: false,
                TestUiStrings.English);

            UIElement[] expected =
            [
                visual.Selection.Screenshot,
                visual.Selection.TranslatedLayer,
                visual.Selection.DimLayer,
                visual.Selection.Sheen,
                visual.Selection.Halo,
                visual.Selection.Accent,
                visual.Selection.SelectionFrame,
                visual.Selection.Ink,
                visual.TextSelection.HighlightLayer,
                visual.Selection.InputSurface,
                visual.Effects.SceneRippleLayer,
                visual.ActivityHost,
                visual.QrCodes.Layer,
                visual.TextSelection.Toolbar.Layer,
                visual.ImageSelection.Toolbar.Layer,
                visual.Bottom.Root,
                visual.Debug.Panel,
            ];

            Assert.Equal(expected, visual.Root.Children.Cast<UIElement>());
            Assert.All(expected.Take(9), layer => Assert.False(layer.IsHitTestVisible));
            // The dim is cached at reduced resolution, inside a clip that keeps a zoomed dim from growing the cache.
            var dimClip = Assert.IsType<Grid>(Assert.Single(visual.Selection.DimLayer.Children));
            Assert.True(dimClip.ClipToBounds);
            Assert.Equal([visual.Selection.Dim, visual.Selection.DimRect], dimClip.Children.Cast<UIElement>());
            if (visual.Selection.Dim.Effect is not null)
                Assert.Equal(0.5, Assert.IsType<System.Windows.Media.BitmapCache>(visual.Selection.DimLayer.CacheMode).RenderAtScale);
            Assert.True(visual.Selection.InputSurface.IsHitTestVisible);
            Assert.Null(visual.TextSelection.Toolbar.Layer.Background);
            Assert.Null(visual.QrCodes.Layer.Background);
            Assert.False(visual.QrCodes.Viewfinders.IsHitTestVisible);
            Assert.Equal(Visibility.Collapsed, visual.TextSelection.Toolbar.Surface.Visibility);
            visual.TextSelection.Toolbar.Show(new Rect(100, 100, 40, 20), new Size(640, 400));
            Assert.Equal(Visibility.Visible, visual.TextSelection.Toolbar.Surface.Visibility);
            Assert.True(visual.TextSelection.CopyButton.IsHitTestVisible);
            Assert.True(visual.TextSelection.SearchButton.IsHitTestVisible);
            Assert.True(visual.Bottom.Root.IsHitTestVisible);
            Assert.Null(visual.Bottom.Root.Background);
            Assert.Equal(
                [visual.Bottom.ResultSlot, visual.Bottom.ActionSlot],
                visual.Bottom.Stack.Children.Cast<UIElement>());
            Assert.Same(visual.Music.ResultHost, Assert.Single(visual.Bottom.ResultSlot.Children));
            Assert.Same(visual.Actions.Tray, Assert.Single(visual.Bottom.ActionSlot.Children));
            Assert.Equal(new Thickness(0, 0, 0, 16), visual.Bottom.ResultSlot.Margin);
            Assert.Equal(new Thickness(), visual.Music.ResultHost.Margin);
            Assert.IsType<System.Windows.Media.TranslateTransform>(visual.Bottom.ResultSlot.RenderTransform);
            Assert.IsType<System.Windows.Media.TranslateTransform>(visual.Bottom.ActionSlot.RenderTransform);
            Assert.Same(visual.Actions.Lift, visual.Actions.Tray.RenderTransform);
            Assert.Same(visual.Root, visual.Debug.Panel.Parent);
            Assert.DoesNotContain(visual.Debug.Panel, visual.ActivityHost.Children.Cast<UIElement>());
            Assert.DoesNotContain(visual.Debug.Panel, visual.Music.ResultHost.Children.Cast<UIElement>());
            Assert.True(visual.Root.Children.IndexOf(visual.Debug.Panel) > visual.Root.Children.IndexOf(visual.Bottom.Root));
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });

        Assert.Null(failure);
    }

    [Fact]
    public void No_providers_produces_a_three_item_tray_and_no_provider_group()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(
                null,
                new Size(640, 400),
                32,
                lightTheme: false,
                TestUiStrings.English);

            Assert.Null(visual.Provider);
            Assert.Equal(3, visual.Actions.Tray.Children.Count);
            Assert.Same(visual.Actions.Chip, visual.Actions.Tray.Children[0]);
            Assert.Same(visual.TranslationAction.Button, visual.Actions.Tray.Children[1]);
            Assert.Same(visual.Music.Button, visual.Actions.Tray.Children[2]);
            Assert.Equal(TestUiStrings.English.MusicRecognitionAction, visual.Music.Button.ToolTip);
            Assert.Equal(
                TestUiStrings.English.MusicRecognitionAction,
                AutomationProperties.GetName(visual.Music.Button));
            Assert.Empty(visual.Bottom.ProviderMenuLayer.Children);
            Assert.Null(visual.Actions.Chip.Effect);
            var chipLayers = Assert.IsType<Grid>(visual.Actions.Chip.Child);
            var shadow = Assert.IsType<Border>(chipLayers.Children[0]);
            var surface = Assert.IsType<Border>(chipLayers.Children[1]);
            Assert.IsType<DropShadowEffect>(shadow.Effect);
            Assert.Equal(new Thickness(), shadow.BorderThickness);
            Assert.Null(surface.Effect);
            Assert.Equal(
                PluginPalette.For(lightTheme: false).SelectionChip.NeutralOutline,
                Assert.IsType<SolidColorBrush>(surface.BorderBrush).Color);
            Assert.Same(surface.Child, visual.Actions.Prompt!.Parent);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });

        Assert.Null(failure);
    }

    [Fact]
    public void Provider_menu_floats_outside_the_bottom_stack()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(
                null,
                new Size(640, 400),
                32,
                lightTheme: false,
                TestUiStrings.English,
                Providers,
                SearchProviderIds.GoogleLens);

            Assert.Same(visual.Provider!.Menu, Assert.Single(visual.Bottom.ProviderMenuLayer.Children));
            Assert.DoesNotContain(visual.Provider.Menu, visual.Bottom.Stack.Children.Cast<UIElement>());
            Assert.Same(visual.Bottom.ProviderMenuLayer, visual.Provider.Menu.Parent);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });

        Assert.Null(failure);
    }

    [Fact]
    public void Bottom_stack_keeps_the_tray_anchored_while_results_grow_upward()
    {
        var failure = RunOnSta(() =>
        {
            const double bottomMargin = 32;
            var visual = OverlayVisualFactory.CreateRoot(
                null,
                new Size(640, 400),
                bottomMargin,
                lightTheme: false,
                TestUiStrings.English);
            Arrange(visual.Root, new Size(640, 400));

            var collapsedTray = BoundsInRoot(visual.Actions.Tray, visual.Root);
            Assert.Equal(400 - bottomMargin, collapsedTray.Bottom, 6);
            Assert.Equal(visual.Actions.Tray.ActualHeight, visual.Bottom.Stack.ActualHeight, 6);

            var match = MusicOverlayVisualPresenter.PresentResult(
                visual.Music,
                MusicRecognitionOutcome.Matched(new ShazamRecognition(
                    "Track", "Artist", null, null, null, null, "https://www.shazam.com/track/1")),
                TestUiStrings.English,
                lightTheme: false,
                TestRemoteImages.Offline,
                _ => { },
                (_, _) => { });
            Arrange(visual.Root, new Size(640, 400));

            var matchedTray = BoundsInRoot(visual.Actions.Tray, visual.Root);
            var matchedResult = BoundsInRoot(match, visual.Root);
            Assert.Equal(collapsedTray.Bottom, matchedTray.Bottom, 6);
            Assert.Equal(collapsedTray.Top, matchedTray.Top, 6);
            Assert.Equal(120, matchedResult.Height, 6);
            Assert.Equal(16, matchedTray.Top - matchedResult.Bottom, 6);

            var state = MusicOverlayVisualPresenter.PresentResult(
                visual.Music,
                MusicRecognitionOutcome.From(MusicRecognitionStatus.NoAudio),
                TestUiStrings.English,
                lightTheme: false,
                TestRemoteImages.Offline,
                _ => { },
                (_, _) => { });
            Arrange(visual.Root, new Size(640, 400));

            var stateTray = BoundsInRoot(visual.Actions.Tray, visual.Root);
            var stateResult = BoundsInRoot(state, visual.Root);
            Assert.Equal(collapsedTray.Bottom, stateTray.Bottom, 6);
            Assert.Equal(16, stateTray.Top - stateResult.Bottom, 6);
            Assert.True(stateResult.Height > 0);

            visual.Music.ResultHost.Visibility = Visibility.Collapsed;
            Arrange(visual.Root, new Size(640, 400));
            var restoredTray = BoundsInRoot(visual.Actions.Tray, visual.Root);
            Assert.Equal(collapsedTray.Top, restoredTray.Top, 6);
            Assert.Equal(collapsedTray.Bottom, restoredTray.Bottom, 6);
            Assert.Equal(visual.Actions.Tray.ActualHeight, visual.Bottom.Stack.ActualHeight, 6);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });

        Assert.Null(failure);
    }

    [Fact]
    public void Provider_configuration_requires_the_initial_provider_to_exist()
    {
        var failure = RunOnSta(() =>
        {
            SearchProviderDescriptor[] providers = [new(SearchProviderIds.GoogleLens, "Google Lens")];
            Assert.Throws<InvalidOperationException>(() => OverlayVisualFactory.CreateRoot(
                null,
                new Size(640, 400),
                32,
                lightTheme: false,
                TestUiStrings.English,
                providers,
                SearchProviderIds.YandexImages));
        });

        Assert.Null(failure);
    }

    private static Exception? RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(30));
        Assert.False(thread.IsAlive, "the STA thread did not finish in time");
        return failure;
    }

    private static void Arrange(FrameworkElement root, Size size)
    {
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
    }

    private static Rect BoundsInRoot(FrameworkElement element, FrameworkElement root)
    {
        var origin = element.TranslatePoint(new Point(), root);
        return new Rect(origin, new Size(element.ActualWidth, element.ActualHeight));
    }
}
