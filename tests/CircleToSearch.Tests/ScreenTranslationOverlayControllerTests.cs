using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CircleToSearch.Capture;
using CircleToSearch.Capture.OverlayInteractions;
using CircleToSearch.Translation;
using CircleToSearch.Ui;
using CircleToSearch.Ui.Effects;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class ScreenTranslationOverlayControllerTests
{
    [Fact]
    public void Consent_fits_a_320_by_200_overlay_and_scrolls_the_full_message()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(320, 200), new Size(320, 200), 10, false, TestUiStrings.English);
            var window = new Window { Width = 320, Height = 200, WindowStyle = WindowStyle.None, Content = visual.Root };
            window.Show();
            window.UpdateLayout();
            var state = new OverlayInteractionState();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction, activity, visual.TranslationOverlay, visual.Bottom, visual.Effects, visual.Root,
                TestUiStrings.English, () => false, () => { }, () => "es", _ => { },
                mode => state.TransitionTo(mode), _ => { }, () => false, false, visual.Selection.Screenshot);
            Click(visual.TranslationAction.Button);
            window.UpdateLayout();

            var card = Card(visual);
            var bounds = card.TransformToAncestor(window).TransformBounds(new Rect(card.RenderSize));
            Assert.True(bounds.Left >= 0, $"Card left edge: {bounds.Left}");
            Assert.True(bounds.Top >= 0, $"Card top edge: {bounds.Top}; card height {card.ActualHeight}; max {card.MaxHeight}; root {visual.Root.ActualHeight}; action {visual.Bottom.ActionSlot.ActualHeight}; stack margin {visual.Bottom.Stack.Margin.Bottom}; result margin {visual.Bottom.ResultSlot.Margin.Bottom}");
            Assert.True(bounds.Right <= window.ActualWidth, $"Card right edge: {bounds.Right}");
            Assert.True(bounds.Bottom <= window.ActualHeight, $"Card bottom edge: {bounds.Bottom}");
            var scroll = Assert.IsType<ScrollViewer>(Row(card).Children[1]);
            Assert.True(scroll.ScrollableHeight > 0);
            var title = Assert.IsType<TextBlock>(Assert.IsType<StackPanel>(scroll.Content).Children[0]);
            Assert.Equal(TestUiStrings.English.TranslationConsentTitle, title.Text);
            Assert.Equal(TestUiStrings.English.TranslationConsentMessage,
                Assert.IsType<TextBlock>(Assert.IsType<StackPanel>(scroll.Content).Children[1]).Text);
            var iconContainer = Assert.IsType<Border>(Row(card).Children[0]);
            var iconTop = iconContainer.TransformToAncestor(card).Transform(new Point()).Y;
            var titleTop = title.TransformToAncestor(card).Transform(new Point()).Y;
            Assert.InRange(Math.Abs(iconTop - titleTop), 0, 4);
            var action = Primary(card);
            var actionBounds = action.TransformToAncestor(window).TransformBounds(new Rect(action.RenderSize));
            Assert.True(actionBounds.Top >= 0 && actionBounds.Bottom <= window.ActualHeight);
            scroll.ScrollToBottom();
            scroll.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Assert.True(scroll.VerticalOffset > 0);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
            window.Close();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Consent_cancel_escape_and_failed_save_leave_consent_pending()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(640, 400), new Size(640, 400), 20, false, TestUiStrings.English);
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            var toasts = new List<ToastNotification>();
            var accepted = false;
            var saves = 0;
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction, activity, visual.TranslationOverlay, visual.Bottom, visual.Effects, visual.Root,
                TestUiStrings.English, () => accepted, () => { saves++; throw new InvalidOperationException("disk"); },
                () => "es", commands.Add, mode => state.TransitionTo(mode), toasts.Add, () => false,
                false, visual.Selection.Screenshot);

            Click(visual.TranslationAction.Button);
            var card = Card(visual);
            Assert.False(visual.Root.Children.Contains(card));
            Assert.Equal(0, visual.Bottom.Stack.Children.IndexOf(visual.TranslationOverlay.StateHost));
            Assert.Equal(TestUiStrings.English.TranslationConsentTitle, Title(card).Text);
            Assert.Equal(TestUiStrings.English.TranslationConsentMessage, Message(card).Text);
            Assert.Same(PluginIcons.TranslateFilled, Icon(card).Data);
            Assert.Equal(TestUiStrings.English.ConsentCancel, Close(card).ToolTip);
            Assert.Equal(TestUiStrings.English.ConsentCancel, AutomationProperties.GetName(Close(card)));
            Assert.Equal(TestUiStrings.English.Continue, Primary(card).Content);
            Click(Close(card));
            Assert.Equal(OverlayInteractionMode.Selecting, state.Mode);
            Assert.Empty(visual.TranslationOverlay.StateHost.Children);

            Click(visual.TranslationAction.Button);
            Assert.True(controller.HandleEscape());
            Assert.Equal(OverlayInteractionMode.Selecting, state.Mode);
            Click(visual.TranslationAction.Button);
            Click(Primary(Card(visual)));
            Assert.Equal(1, saves);
            Assert.False(accepted);
            Assert.Empty(commands);
            Assert.Equal(OverlayInteractionMode.Selecting, state.Mode);
            Assert.Empty(visual.TranslationOverlay.StateHost.Children);
            Assert.Equal(TestUiStrings.English.SavingFailed("disk"), Assert.Single(toasts).Message);
            Click(visual.TranslationAction.Button);
            Assert.True(controller.IsConsentOpen);
            Assert.Empty(commands);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(TranslationFailure.Network, "Translation failed because the network is unavailable.", true)]
    [InlineData(TranslationFailure.Timeout, "Translation timed out.", true)]
    [InlineData(TranslationFailure.Service, "The screen could not be translated.", true)]
    [InlineData(TranslationFailure.BadResponse, "The screen could not be translated.", true)]
    [InlineData(TranslationFailure.RateLimited, "The translation service rate limit was reached.", false)]
    [InlineData(TranslationFailure.None, "The screen could not be translated.", true)]
    public void Terminal_failures_show_a_state_card_without_a_toast(
        TranslationFailure kind, string message, bool canRetry)
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(640, 400), new Size(640, 400), 20, false, TestUiStrings.English);
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            var toasts = new List<ToastNotification>();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction, activity, visual.TranslationOverlay, visual.Bottom, visual.Effects, visual.Root,
                TestUiStrings.English, () => true, () => { }, () => "es", commands.Add,
                mode => state.TransitionTo(mode), toasts.Add, () => false, false, visual.Selection.Screenshot);
            Click(visual.TranslationAction.Button);
            var request = Assert.IsType<ScreenTranslationRequested>(Assert.Single(commands));
            controller.ShowFailure(request.RequestId, kind);

            Assert.Equal(OverlayInteractionMode.TranslationResult, state.Mode);
            var card = Card(visual);
            Assert.Equal(message, Message(card).Text);
            Assert.Equal(TestUiStrings.English.TranslationResultTitle, AutomationProperties.GetName(card));
            Assert.Same(PluginIcons.TranslateFilled, Icon(card).Data);
            Assert.Equal(TestUiStrings.English.Close, Close(card).ToolTip);
            Assert.Equal(canRetry, ActionButton(card) is not null);
            Assert.Empty(toasts);
            Assert.Equal(Visibility.Collapsed, visual.TranslationAction.LoadingIndicator.Visibility);
            Assert.Equal(Visibility.Collapsed, visual.ActivityHost.Visibility);
            Assert.True(controller.HandleEscape());
            Assert.Equal(OverlayInteractionMode.Selecting, state.Mode);
            Assert.False(visual.Bottom.Stack.Children.Contains(visual.TranslationOverlay.StateHost));
            Assert.Single(commands);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Retry_reuses_the_failed_target_and_image_with_a_new_request_id_once()
    {
        var failure = RunOnSta(() =>
        {
            var image = Source(640, 400);
            var visual = OverlayVisualFactory.CreateRoot(image, new Size(640, 400), 20, false, TestUiStrings.English);
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            var target = "de";
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction, activity, visual.TranslationOverlay, visual.Bottom, visual.Effects, visual.Root,
                TestUiStrings.English, () => true, () => { }, () => target, commands.Add,
                mode => state.TransitionTo(mode), _ => { }, () => false, false, visual.Selection.Screenshot);
            Click(visual.TranslationAction.Button);
            var first = Assert.IsType<ScreenTranslationRequested>(Assert.Single(commands));
            controller.ShowFailure(first.RequestId, TranslationFailure.Network);
            target = "fr";
            var oldCard = Card(visual);
            var retry = Primary(oldCard);
            Click(retry);
            Click(retry);
            var second = Assert.IsType<ScreenTranslationRequested>(commands[1]);
            Assert.Equal(2, commands.Count);
            Assert.NotEqual(first.RequestId, second.RequestId);
            Assert.Same(image, second.Image);
            Assert.Equal("de", second.TargetLanguageTag);
            Assert.Equal(OverlayInteractionMode.Translating, state.Mode);
            Assert.Equal(Visibility.Visible, visual.TranslationAction.LoadingIndicator.Visibility);
            Assert.Equal(Visibility.Visible, visual.ActivityHost.Visibility);
            controller.ShowFailure(first.RequestId, TranslationFailure.RateLimited);
            controller.ShowResult(new ScreenTranslationResult(first.RequestId, image));
            Assert.Equal(OverlayInteractionMode.Translating, state.Mode);
            Assert.True(controller.IsTranslating);
            Assert.Equal(Visibility.Visible, visual.ActivityHost.Visibility);
            controller.CancelForClosing();
            Assert.Equal(Visibility.Collapsed, visual.ActivityHost.Visibility);
            Assert.False(visual.Bottom.Stack.Children.Contains(visual.TranslationOverlay.StateHost));
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Canceled_failure_stays_silent_and_returns_to_selecting()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(320, 200), new Size(320, 200), 10, false, TestUiStrings.English);
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            var toasts = new List<ToastNotification>();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction, activity, visual.TranslationOverlay, visual.Bottom, visual.Effects, visual.Root,
                TestUiStrings.English, () => true, () => { }, () => "es", commands.Add,
                mode => state.TransitionTo(mode), toasts.Add, () => false, false, visual.Selection.Screenshot);
            Click(visual.TranslationAction.Button);
            controller.ShowFailure(Assert.IsType<ScreenTranslationRequested>(commands[0]).RequestId, TranslationFailure.Canceled);
            Assert.Equal(OverlayInteractionMode.Selecting, state.Mode);
            Assert.Empty(toasts);
            Assert.Empty(visual.TranslationOverlay.StateHost.Children);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Closing_during_animated_exit_removes_the_host_and_old_callbacks()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(640, 400), new Size(640, 400), 20, false, TestUiStrings.English);
            var window = new Window { Width = 640, Height = 400, Content = visual.Root };
            window.Show();
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => true);
            using (var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction, activity, visual.TranslationOverlay, visual.Bottom, visual.Effects, visual.Root,
                TestUiStrings.English, () => true, () => { }, () => "es", commands.Add,
                mode => state.TransitionTo(mode), _ => { }, () => true, false, visual.Selection.Screenshot))
            {
                Click(visual.TranslationAction.Button);
                var request = Assert.IsType<ScreenTranslationRequested>(commands[0]);
                controller.ShowFailure(request.RequestId, TranslationFailure.Network);
                var oldCard = Card(visual);
                Click(Close(oldCard));
                controller.CancelForClosing();
                Click(Primary(oldCard));
                Assert.Single(commands);
                Assert.Equal(Visibility.Collapsed, visual.ActivityHost.Visibility);
                Assert.False(visual.Bottom.Stack.Children.Contains(visual.TranslationOverlay.StateHost));
                Assert.Empty(visual.TranslationOverlay.StateHost.Children);
            }
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
            window.Close();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Replacing_an_exiting_card_keeps_the_new_card_after_the_old_animation_completes()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(640, 400), new Size(640, 400), 20, false, TestUiStrings.English);
            var window = new Window { Width = 640, Height = 400, Content = visual.Root };
            window.Show();
            var state = new OverlayInteractionState();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => true);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction, activity, visual.TranslationOverlay, visual.Bottom, visual.Effects, visual.Root,
                TestUiStrings.English, () => false, () => { }, () => "es", _ => { },
                mode => state.TransitionTo(mode), _ => { }, () => true, false, visual.Selection.Screenshot);
            Click(visual.TranslationAction.Button);
            var old = Card(visual);
            Click(Close(old));
            Click(visual.TranslationAction.Button);
            var replacement = Card(visual);
            Assert.NotSame(old, replacement);
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            Assert.Same(replacement, Card(visual));
            Assert.Equal(OverlayInteractionMode.TranslationConsent, state.Mode);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
            window.Close();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Consent_waiting_cancel_and_show_original_follow_state_machine()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(640, 400), new System.Windows.Size(640, 400), 20, false, TestUiStrings.English);
            var window = new Window { Width = 640, Height = 400, Content = visual.Root };
            window.Show();
            window.UpdateLayout();
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            var consent = false;
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction,
                activity,
                visual.TranslationOverlay,
                visual.Bottom,
                visual.Effects,
                visual.Root,
                TestUiStrings.English,
                () => consent,
                () => consent = true,
                () => "es",
                commands.Add,
                target => state.TransitionTo(target),
                _ => { },
                () => false,
                false,
                visual.Selection.Screenshot);

            visual.TranslationAction.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(OverlayInteractionMode.TranslationConsent, state.Mode);
            Assert.True(controller.IsConsentOpen);
            Assert.Empty(commands);
            Assert.Equal(Visibility.Collapsed, visual.ActivityHost.Visibility);

            var consentCard = Assert.IsType<Border>(Assert.Single(visual.TranslationOverlay.StateHost.Children));
            var consentRoot = Assert.IsType<Grid>(consentCard.Child);
            var continueButton = Assert.IsType<Button>(consentRoot.Children[2]);
            continueButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(consent);
            Assert.Equal(OverlayInteractionMode.Translating, state.Mode);
            Assert.True(controller.IsTranslating);
            Assert.Equal(TestUiStrings.English.Translating, visual.TranslationAction.Button.ToolTip);
            Assert.Equal(Visibility.Visible, visual.TranslationAction.LoadingIndicator.Visibility);
            Assert.Equal(1, visual.TranslationAction.LoadingIndicator.Opacity);
            Assert.Equal(0, visual.TranslationAction.Icon.Opacity);
            Assert.Equal(Visibility.Visible, visual.ActivityHost.Visibility);
            Assert.Equal(
                TestUiStrings.English.Translating,
                Assert.Single(Descendants(visual.ActivityHost).OfType<TextBlock>()).Text);
            var request = Assert.IsType<ScreenTranslationRequested>(Assert.Single(commands));
            controller.ShowResult(new ScreenTranslationResult(request.RequestId, Source(640, 400)));
            Assert.Equal(OverlayInteractionMode.TranslationShown, state.Mode);
            Assert.True(controller.IsTranslationShown);
            Assert.Equal(TestUiStrings.English.ShowOriginal, visual.TranslationAction.Button.ToolTip);
            Assert.Equal(
                TestUiStrings.English.ShowOriginal,
                AutomationProperties.GetName(visual.TranslationAction.Button));
            Assert.Same(
                PluginIcons.ShowOriginalFilled,
                visual.TranslationAction.Icon.Data);
            Assert.Equal(Visibility.Collapsed, visual.TranslationAction.LoadingIndicator.Visibility);
            Assert.Equal(Visibility.Collapsed, visual.ActivityHost.Visibility);
            Assert.Equal(1, visual.TranslationAction.Icon.Opacity);
            Assert.Equal(0, visual.Effects.SceneRipples.ActiveCount);

            visual.TranslationAction.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(OverlayInteractionMode.Selecting, state.Mode);
            Assert.False(controller.IsTranslationShown);
            Assert.Equal(TestUiStrings.English.Translate, visual.TranslationAction.Button.ToolTip);
            Assert.Same(
                PluginIcons.TranslateFilled,
                visual.TranslationAction.Icon.Data);

            visual.TranslationAction.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(OverlayInteractionMode.TranslationShown, state.Mode);
            Assert.True(controller.IsTranslationShown);
            Assert.Single(commands);
            Assert.Equal(Visibility.Collapsed, visual.ActivityHost.Visibility);

            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
            window.Close();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Successful_translation_emits_accent_scene_ripple()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(
                Source(640, 400),
                new System.Windows.Size(640, 400),
                20,
                false,
                TestUiStrings.English);
            var rippleLayerIndex = visual.Root.Children.IndexOf(visual.Effects.SceneRippleLayer);
            visual.Effects.SceneRipples.Dispose();
            visual.Root.Children.Remove(visual.Effects.SceneRippleLayer);
            var rippleLayer = new Canvas { IsHitTestVisible = false };
            visual.Root.Children.Insert(rippleLayerIndex, rippleLayer);
            using var ripples = new SceneRippleHost(rippleLayer, animationsEnabled: true);
            var effects = new OverlayEffectsVisual(rippleLayer, ripples);
            var window = new Window { Width = 640, Height = 400, Content = visual.Root };
            window.Show();
            window.UpdateLayout();
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => true);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction,
                activity,
                visual.TranslationOverlay,
                visual.Bottom,
                effects,
                visual.Root,
                TestUiStrings.English,
                () => true,
                () => { },
                () => "es",
                commands.Add,
                target => state.TransitionTo(target),
                _ => { },
                () => true,
                false,
                visual.Selection.Screenshot);

            visual.TranslationAction.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var request = Assert.IsType<ScreenTranslationRequested>(Assert.Single(commands));
            controller.ShowResult(new ScreenTranslationResult(request.RequestId, Source(640, 400)));
            Assert.True(controller.HasPendingCompletionRipple);

            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

            Assert.False(controller.HasPendingCompletionRipple);
            Assert.Equal(1, ripples.ActiveCount);
            var effect = Assert.Single(rippleLayer.Children.OfType<Canvas>());
            var wash = Assert.Single(effect.Children.OfType<System.Windows.Shapes.Rectangle>());
            Assert.Equal(
                PluginPalette.WithAlpha(SystemAccentColor.Read(), 0.05),
                Assert.IsType<SolidColorBrush>(wash.Fill).Color);

            visual.Music.Waveform.Dispose();
            window.Close();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Repeated_translate_click_cancels_only_active_translation()
    {
        var failure = RunOnSta(() =>
        {
            var visual = OverlayVisualFactory.CreateRoot(Source(320, 200), new System.Windows.Size(320, 200), 10, false, TestUiStrings.English);
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction,
                activity,
                visual.TranslationOverlay,
                visual.Bottom,
                visual.Effects,
                visual.Root,
                TestUiStrings.English,
                () => true,
                () => { },
                () => "es",
                commands.Add,
                target => state.TransitionTo(target),
                _ => { },
                () => false,
                false,
                visual.Selection.Screenshot);

            visual.TranslationAction.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var request = Assert.IsType<ScreenTranslationRequested>(Assert.Single(commands));
            visual.TranslationAction.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var cancel = Assert.IsType<CancelScreenTranslation>(commands[1]);
            Assert.Equal(request.RequestId, cancel.RequestId);
            Assert.Equal(OverlayInteractionMode.Selecting, state.Mode);
            Assert.False(controller.IsTranslating);
            Assert.Equal(Visibility.Collapsed, visual.ActivityHost.Visibility);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void High_res_region_patch_is_kept_for_zoom_toggled_committed_and_cleared_on_close()
    {
        var failure = RunOnSta(() =>
        {
            var original = Source(640, 400);
            var visual = OverlayVisualFactory.CreateRoot(original, new Size(320, 200), 20, false, TestUiStrings.English);
            var mapper = new OverlayCoordinateMapper(scale: 2, overscan: true, new System.Drawing.Size(640, 400));
            var state = new OverlayInteractionState();
            var commands = new List<IOverlayCommand>();
            using var activity = new OverlayActivityPresenter(visual.ActivityHost, () => false);
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction,
                activity,
                visual.TranslationOverlay,
                visual.Bottom,
                visual.Effects,
                visual.Root,
                TestUiStrings.English,
                () => true,
                () => { },
                () => "ru",
                commands.Add,
                target => state.TransitionTo(target),
                _ => { },
                () => false,
                false,
                visual.Selection.Screenshot,
                translatedLayer: visual.Selection.TranslatedLayer,
                mapper: mapper);

            var region = new System.Drawing.Rectangle(100, 60, 200, 100);
            controller.SetRegion(region);
            controller.Toggle();
            var regionRequest = Assert.IsType<ScreenTranslationRequested>(Assert.Single(commands));
            var highRes = Source(500, 250);
            controller.ShowResult(new(regionRequest.RequestId, highRes));

            Assert.Equal(640, ((BitmapSource)visual.Selection.Screenshot.Source).PixelWidth);
            var patch = Assert.IsType<Image>(Assert.Single(visual.Selection.TranslatedLayer.Children));
            Assert.Same(highRes, patch.Source);
            Assert.Equal(BitmapScalingMode.HighQuality, RenderOptions.GetBitmapScalingMode(patch));
            Assert.Equal(51, Canvas.GetLeft(patch));
            Assert.Equal(31, Canvas.GetTop(patch));
            Assert.Equal(100, patch.Width);
            Assert.Equal(50, patch.Height);

            // Toggle to original removes the patch; toggle back restores it from cache.
            controller.Toggle();
            Assert.Empty(visual.Selection.TranslatedLayer.Children);
            controller.Toggle();
            Assert.Same(patch, Assert.Single(visual.Selection.TranslatedLayer.Children));

            // Dismissing selection commits the patch so it stays sharp while panning/zooming.
            controller.CommitVisibleImage();
            state.TransitionTo(OverlayInteractionMode.Selecting);
            Assert.Same(patch, Assert.Single(visual.Selection.TranslatedLayer.Children));

            // Translating an overlapping large region (e.g. Ctrl+A) hides only intersecting committed patches.
            var disjoint = new System.Drawing.Rectangle(400, 260, 160, 80);
            controller.SetRegion(disjoint);
            controller.Toggle();
            var disjointRequest = Assert.IsType<ScreenTranslationRequested>(commands[1]);
            controller.ShowResult(new(disjointRequest.RequestId, Source(400, 200)));
            var disjointPatch = Assert.IsType<Image>(visual.Selection.TranslatedLayer.Children[1]);
            controller.CommitVisibleImage();
            state.TransitionTo(OverlayInteractionMode.Selecting);

            controller.SetRegion(new System.Drawing.Rectangle(0, 0, 350, 220));
            controller.Toggle();
            var overlapRequest = Assert.IsType<ScreenTranslationRequested>(commands[2]);
            controller.ShowResult(new(overlapRequest.RequestId, Source(350, 220)));
            Assert.Equal(Visibility.Collapsed, patch.Visibility);
            Assert.Equal(Visibility.Visible, disjointPatch.Visibility);
            controller.Toggle();
            Assert.Equal(Visibility.Visible, patch.Visibility);
            controller.Toggle();
            Assert.Equal(Visibility.Collapsed, patch.Visibility);
            controller.CommitVisibleImage();
            state.TransitionTo(OverlayInteractionMode.Selecting);
            Assert.Same(disjointPatch, Assert.Single(visual.Selection.TranslatedLayer.Children));

            // Translating the whole screen hides the remaining committed patch; SetRegion commits that cleanup.
            controller.Toggle();
            var wholeRequest = Assert.IsType<ScreenTranslationRequested>(commands[3]);
            controller.ShowResult(new(wholeRequest.RequestId, Source(640, 400)));
            Assert.Equal(Visibility.Collapsed, disjointPatch.Visibility);
            controller.SetRegion(new System.Drawing.Rectangle(10, 10, 40, 40));
            Assert.Empty(visual.Selection.TranslatedLayer.Children);

            controller.CancelForClosing();
            Assert.Empty(visual.Selection.TranslatedLayer.Children);
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });
        Assert.Null(failure);
    }

    [Fact]
    public void Translation_halo_pulse_stops_all_animations_on_restore_and_dispose()
    {
        var failure = RunOnSta(() =>
        {
            using var time = ManualAnimationClock.Install();
            var visual = OverlayVisualFactory.CreateRoot(
                Source(640, 400),
                new Size(640, 400),
                32,
                lightTheme: false,
                TestUiStrings.English);
            using var activity = new OverlayActivityPresenter(
                visual.ActivityHost,
                () => false,
                new OverlayBackdropSampler(visual.Selection));
            var commands = new List<IOverlayCommand>();
            var targetLanguage = "en";
            using var controller = new ScreenTranslationOverlayController(
                visual.TranslationAction,
                activity,
                visual.TranslationOverlay,
                visual.Bottom,
                visual.Effects,
                visual.Root,
                TestUiStrings.English,
                () => true,
                () => { },
                () => targetLanguage,
                commands.Add,
                _ => { },
                _ => { },
                () => true,
                lightTheme: false,
                visual.Selection.Screenshot,
                (_, _) => { });

            Click(visual.TranslationAction.Button);
            var animatedHalo = Assert.IsType<System.Windows.Media.Effects.DropShadowEffect>(
                OverlayVisualResources.GetButtonShadow(visual.TranslationAction.Button));
            time.Advance(260);
            Assert.True(animatedHalo.HasAnimatedProperties);

            var request = Assert.IsType<ScreenTranslationRequested>(Assert.Single(commands));
            controller.ShowResult(new(request.RequestId, Source(640, 400)));
            Assert.False(DependencyPropertyHelper.GetValueSource(
                animatedHalo, System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty).IsAnimated);
            time.Advance(220);
            Assert.False(animatedHalo.HasAnimatedProperties);

            Click(visual.TranslationAction.Button);
            targetLanguage = "de";
            Click(visual.TranslationAction.Button);
            var disposedHalo = Assert.IsType<System.Windows.Media.Effects.DropShadowEffect>(
                OverlayVisualResources.GetButtonShadow(visual.TranslationAction.Button));
            time.Advance(260);
            Assert.True(disposedHalo.HasAnimatedProperties);

            controller.Dispose();
            Assert.False(disposedHalo.HasAnimatedProperties);

            visual.Music.LoadingIndicator.Dispose();
            visual.Music.Waveform.Dispose();
            visual.Effects.SceneRipples.Dispose();
        });
        Assert.Null(failure);
    }

    private static BitmapSource Source(int width, int height)
    {
        var stride = width * 4;
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null,
            new byte[stride * height], stride);
        image.Freeze();
        return image;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static Border Card(OverlayVisual visual) => Assert.IsType<Border>(Assert.Single(visual.TranslationOverlay.StateHost.Children));
    private static Grid Root(Border card) => Assert.IsType<Grid>(card.Child);
    private static StackPanel Row(Border card) => Assert.IsType<StackPanel>(Root(card).Children[1]);
    private static TextBlock Title(Border card) => Assert.IsType<TextBlock>(Assert.IsType<StackPanel>(Row(card).Children[1]).Children[0]);
    private static TextBlock Message(Border card) => Row(card).Children[1] is TextBlock message
        ? message : Assert.IsType<TextBlock>(Assert.IsType<StackPanel>(Row(card).Children[1]).Children[1]);
    private static System.Windows.Shapes.Path Icon(Border card) =>
        Assert.IsType<System.Windows.Shapes.Path>(Assert.IsType<Border>(Row(card).Children[0]).Child);
    private static Button Close(Border card) => Assert.IsType<Button>(Root(card).Children[0]);
    private static Button? ActionButton(Border card) => Root(card).Children.OfType<Button>().Skip(1).SingleOrDefault();
    private static Button Primary(Border card) => Assert.IsType<Button>(ActionButton(card));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static Exception? RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return failure;
    }
}
