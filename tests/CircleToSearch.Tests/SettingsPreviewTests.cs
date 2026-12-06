using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CircleToSearch.Interop;
using CircleToSearch.MusicRecognition;
using CircleToSearch.MusicRecognition.Shazam;
using CircleToSearch.Search;
using CircleToSearch.Settings;
using CircleToSearch.Shell;
using CircleToSearch.Shell.SettingsPreview;
using CircleToSearch.TextRecognition;
using CircleToSearch.Ui;
using CircleToSearch.Ui.Effects;
using CircleToSearch.Capture;
using CircleToSearch.Updates;
using Xunit;
using static CircleToSearch.Tests.WpfUi;

namespace CircleToSearch.Tests;

[Trait("Category", "Slow")]
public sealed class SettingsPreviewTests
{
    [Fact]
    public void Shortcut_dialog_shows_recorded_keys_as_keycaps_explains_invalid_keys_and_saves() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            window.Activate();
            Click(window, "edit");
            CompleteDialogTransition(window, time, open: true);
            var input = Find<Border>(window, "ShortcutInput");
            var prompt = Find<TextBlock>(window, "ShortcutPrompt");
            var save = Find<Button>(window, "SaveShortcut");
            // Keyboard focus needs the test window in the foreground, which another app can take.
            if (window.IsActive) Assert.True(input.IsKeyboardFocused);
            Assert.Equal(TestUiStrings.English.SettingsPreviewText("press_shortcut"), prompt.Text);
            Assert.True(prompt.IsVisible);
            Assert.Empty(ShortcutLabels(window, "ShortcutDraftKeys"));

            PressKey(input, Key.A, ModifierKeys.None);
            Assert.Equal(TestUiStrings.English.SettingsShortcutInvalid, prompt.Text);
            Assert.True(prompt.IsVisible);
            Assert.Empty(ShortcutLabels(window, "ShortcutDraftKeys"));
            Assert.False(save.IsEnabled);

            PressKey(input, Key.X, ModifierKeys.Control | ModifierKeys.Alt);
            Assert.False(prompt.IsVisible);
            Assert.Equal(["Ctrl", "Alt", "X"], ShortcutLabels(window, "ShortcutDraftKeys"));
            Assert.True(save.IsEnabled);

            Click(window, "save");
            CompleteDialogTransition(window, time, open: false);
            Assert.Equal("Ctrl+Alt+X", harness.Settings.Snapshot.HotkeyGesture);
            Assert.Equal(["Ctrl", "Alt", "X"], ShortcutLabels(window, "ShortcutKeys"));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Closing_the_window_while_recording_resumes_the_hotkey() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        window.Show();
        Click(window, "edit");
        CompleteDialogTransition(window, time, open: true);
        Assert.True(harness.HotkeyPause.IsActive);

        window.Close();

        Assert.False(harness.HotkeyPause.IsActive);
    });

    [Fact]
    public void Shortcut_dialog_pauses_the_hotkey_and_records_print_screen_alone_on_release() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Assert.False(harness.HotkeyPause.IsActive);
            Click(window, "edit");
            CompleteDialogTransition(window, time, open: true);
            Assert.True(harness.HotkeyPause.IsActive);
            var input = Find<Border>(window, "ShortcutInput");
            var save = Find<Button>(window, "SaveShortcut");

            PressKey(input, Key.A, ModifierKeys.None, release: true);
            PressKey(input, Key.PrintScreen, ModifierKeys.None);
            Assert.Empty(ShortcutLabels(window, "ShortcutDraftKeys"));
            Assert.False(save.IsEnabled);

            PressKey(input, Key.PrintScreen, ModifierKeys.None, release: true);
            Assert.Equal(["PrtSc"], ShortcutLabels(window, "ShortcutDraftKeys"));
            Assert.True(save.IsEnabled);

            Click(window, "save");
            CompleteDialogTransition(window, time, open: false);
            Assert.Equal("PrintScreen", harness.Settings.Snapshot.HotkeyGesture);
            Assert.Equal(["PrtSc"], ShortcutLabels(window, "ShortcutKeys"));
            Assert.False(harness.HotkeyPause.IsActive);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dialog_and_scrim_animate_in_and_out_retarget_and_restore_focus_after_closing(bool light) => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(light).Window;
        try
        {
            window.Show();
            window.Activate();
            Pump();
            var edit = LogicalChildren(window).OfType<Button>().Single(button => Equals(button.Tag, "edit"));
            var workspace = Find<Grid>(window, "Workspace");
            var layer = Find<Border>(window, "DialogLayer");
            var surface = Find<FrameworkElement>(window, "DialogMotionSurface");
            var scrim = Find<Border>(window, "DialogScrim");
            var transforms = (TransformGroup)surface.RenderTransform;
            var scale = transforms.Children.OfType<ScaleTransform>().Single();
            var translation = transforms.Children.OfType<TranslateTransform>().Single();
            edit.Focus();
            Click(window, "edit");
            Assert.False(workspace.IsEnabled);
            Assert.Equal(Visibility.Visible, layer.Visibility);
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(60);
                Assert.InRange(surface.Opacity, 0.001, 0.999);
                Assert.InRange(scrim.Opacity, 0.001, 0.999);
                Assert.InRange(scale.ScaleX, 0.96, 0.9999);
                Assert.InRange(translation.Y, 0.001, 12);
                Assert.True(scrim.RenderTransform.Value.IsIdentity);
                var opacity = surface.Opacity;
                var backdrop = scrim.Opacity;
                var y = translation.Y;
                Click(window, "cancel");
                Assert.Equal(opacity, surface.Opacity);
                Assert.Equal(backdrop, scrim.Opacity);
                Assert.Equal(y, translation.Y);
                Assert.False(surface.IsHitTestVisible);
                Assert.False(workspace.IsEnabled);
                time.Advance(40);
                opacity = surface.Opacity;
                backdrop = scrim.Opacity;
                y = translation.Y;
                Click(window, "edit");
                Assert.Equal(opacity, surface.Opacity);
                Assert.Equal(backdrop, scrim.Opacity);
                Assert.Equal(y, translation.Y);
            }
            CompleteDialogTransition(window, time, open: true);
            Assert.True(surface.IsHitTestVisible);
            Assert.Equal(1, scale.ScaleX);
            Assert.Equal(1, scale.ScaleY);
            Assert.Equal(0, translation.Y);
            Assert.Equal(1, scrim.Opacity);
            Assert.False(workspace.IsEnabled);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-hotkey-dialog-open.png");

            window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(65);
                Assert.Equal(Visibility.Visible, layer.Visibility);
                Assert.InRange(surface.Opacity, 0.001, 0.999);
                Assert.InRange(scrim.Opacity, 0.001, 0.999);
                Assert.False(workspace.IsEnabled);
                Assert.False(surface.IsHitTestVisible);
                if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                    Capture(window, $"settings-{(light ? "light" : "dark")}-hotkey-dialog-exit.png");
            }
            CompleteDialogTransition(window, time, open: false);
            Assert.True(workspace.IsEnabled);
            Assert.Equal(0, scrim.Opacity);
            Assert.Same(edit, Keyboard.FocusedElement);
            Click(window, "edit");
            window.Hide();
            time.Advance(240);
            window.Show();
            Pump();
            Assert.Equal(Visibility.Collapsed, layer.Visibility);
            Assert.True(workspace.IsEnabled);
            Click(window, "edit");
            window.Close();
            time.Advance(240);
            Assert.Equal(Visibility.Collapsed, layer.Visibility);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dropdowns_reveal_from_the_anchor_rotate_the_arrow_and_reset_on_close(bool light) => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(light).Window;
        try
        {
            Find<RadioButton>(window, "Nav_search").IsChecked = true;
            window.Show();
            window.Top = 20;
            Pump();
            var combo = Find<ComboBox>(window, "TextSearch");
            var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
            var surface = (FrameworkElement)combo.Template.FindName("DropdownSurface", combo);
            var arrow = (FrameworkElement)combo.Template.FindName("DropdownArrow", combo);
            var rotation = (RotateTransform)arrow.RenderTransform;
            var reveal = (RectangleGeometry)surface.Clip;
            combo.Focus();
            combo.IsDropDownOpen = true;
            Pump();
            Assert.True(popup.IsOpen);
            Assert.Equal(PopupAnimation.None, popup.PopupAnimation);
            Assert.Equal(1, surface.Opacity);
            Assert.Equal(0, reveal.Rect.Y);
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(45);
                Assert.InRange(reveal.Rect.Height, 0.001, surface.ActualHeight - 0.001);
                Assert.InRange(rotation.Angle, 0.001, 179.999);
            }
            time.Advance(240);
            Assert.Equal(new Rect(surface.RenderSize), reveal.Rect);
            Assert.Equal(180, rotation.Angle);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
            {
                Capture(window, $"settings-{(light ? "light" : "dark")}-dropdown-arrow.png");
                SavePng(surface, $"settings-{(light ? "light" : "dark")}-dropdown-menu.png");
            }
            combo.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(combo), 0, Key.Escape)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });
            Pump();
            Assert.False(combo.IsDropDownOpen);
            Assert.True(reveal.Rect.IsEmpty);
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(45);
                Assert.InRange(rotation.Angle, 0.001, 179.999);
            }
            var angle = rotation.Angle;
            combo.IsDropDownOpen = true;
            Assert.Equal(angle, rotation.Angle);
            time.Advance(240);
            Assert.Equal(180, rotation.Angle);
            combo.IsDropDownOpen = false;
            time.Advance(200);
            Assert.Equal(0, rotation.Angle);

            popup.Placement = PlacementMode.Top;
            window.Top = 350;
            combo.IsDropDownOpen = true;
            Pump();
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(45);
                Assert.True(reveal.Rect.Y > 0);
                Assert.Equal(surface.ActualHeight, reveal.Rect.Bottom, 3);
            }
            window.Hide();
            Pump();
            Assert.False(combo.IsDropDownOpen);
            Assert.Equal(0, rotation.Angle);
            Assert.True(reveal.Rect.IsEmpty);
            window.Show();
            window.Top = 20;
            Pump();
            foreach (var (name, page) in new[] { ("AppLanguage", "general"), ("Cleanup", "general"), ("TextSearch", "search"), ("OcrLanguage", "text") })
            {
                Find<RadioButton>(window, "Nav_" + page).IsChecked = true;
                CompletePageTransition(window, time);
                var other = Find<ComboBox>(window, name);
                other.BringIntoView();
                Pump();
                other.IsDropDownOpen = true;
                time.Advance(250);
                var otherSurface = (FrameworkElement)other.Template.FindName("DropdownSurface", other);
                Assert.Equal(new Rect(otherSurface.RenderSize), ((RectangleGeometry)otherSurface.Clip).Rect);
                other.IsDropDownOpen = false;
            }
            Find<RadioButton>(window, "Nav_search").IsChecked = true;
            CompletePageTransition(window, time);
            combo.IsDropDownOpen = true;
            window.Close();
            time.Advance(250);
            Assert.False(popup.IsOpen);
            Assert.Equal(0, rotation.Angle);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Toggles_have_solid_capsules_and_animate_without_jumping_on_reversal(bool light) => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(light).Window;
        try
        {
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            window.Show();
            Pump();
            var toggle = Find<CheckBox>(window, "Launch");
            T Part<T>(string name) => (T)toggle.Template.FindName(name, toggle);
            var translation = (TranslateTransform)Part<Grid>("Thumb").RenderTransform;
            var onTrack = Part<System.Windows.Shapes.Rectangle>("OnTrack");
            var offTrack = Part<System.Windows.Shapes.Rectangle>("OffTrack");
            Assert.Equal(40, toggle.ActualWidth);
            Assert.Equal(20, toggle.ActualHeight);
            Assert.Equal(20, translation.X);
            Assert.Equal(1, onTrack.Opacity);
            Assert.Equal(0, offTrack.Opacity);
            var accent = ((SolidColorBrush)onTrack.Fill).Color;
            foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                var width = (int)(40 * scale);
                var height = (int)(20 * scale);
                var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(toggle);
                var pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);
                // The middle of the capsule has no thumb: its fill must remain solid from top to bottom.
                for (var y = 1; y < height - 1; y++)
                {
                    var index = (y * width + width / 2) * 4;
                    Assert.Equal(new[] { accent.B, accent.G, accent.R, accent.A }, pixels[index..(index + 4)]);
                }
            }

            toggle.IsChecked = false;
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(60);
                Assert.InRange(translation.X, 0.001, 19.999);
                Assert.InRange(onTrack.Opacity, 0.001, 0.999);
                Assert.Equal(1, onTrack.Opacity + offTrack.Opacity, 3);
                var position = translation.X;
                var opacity = onTrack.Opacity;
                toggle.IsChecked = true;
                Assert.Equal(position, translation.X);
                Assert.Equal(opacity, onTrack.Opacity);
                time.Advance(240);
                Assert.Equal(20, translation.X);
                Assert.Equal(1, onTrack.Opacity);
                toggle.IsChecked = false;
            }
            time.Advance(240);
            Assert.Equal(0, translation.X);
            Assert.Equal(0, onTrack.Opacity);
            Assert.Equal(1, offTrack.Opacity);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-toggle-off.png");

            // A disabled animation policy keeps the same endpoints, without delaying a toggle.
            var root = (FrameworkElement)VisualTreeHelper.GetChild(toggle, 0);
            var states = VisualStateManager.GetVisualStateGroups(root).OfType<VisualStateGroup>().Single();
            Assert.Equal(UiAnimationPolicy.ToggleTransitionDuration, states.Transitions.OfType<VisualTransition>().Single().GeneratedDuration);
            states.Transitions.OfType<VisualTransition>().Single().GeneratedDuration = new Duration(TimeSpan.Zero);
            toggle.IsChecked = true;
            time.Advance(1);
            Assert.Equal(20, translation.X);
            Assert.Equal(1, onTrack.Opacity);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-toggle-on.png");

            Find<RadioButton>(window, "Nav_hotkeys").IsChecked = true;
            CompletePageTransition(window, time);
            var ignore = Find<CheckBox>(window, "IgnoreFullscreen");
            ignore.IsChecked = false;
            time.Advance(240);
            Assert.Equal(0, ((TranslateTransform)((Grid)ignore.Template.FindName("Thumb", ignore)).RenderTransform).X);
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            CompletePageTransition(window, time);
            Assert.Equal(20, translation.X);
            Assert.Equal(1, onTrack.Opacity);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Content_exits_down_then_enters_up_and_rapid_navigation_keeps_only_the_latest_page(bool light) => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(light).Window;
        try
        {
            var surface = Find<FrameworkElement>(window, "PageTransitionSurface");
            var translation = (TranslateTransform)surface.RenderTransform;
            var scroll = Find<ScrollViewer>(window, "PageScroll");
            var general = Find<StackPanel>(window, "Page_general");
            var search = Find<StackPanel>(window, "Page_search");
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            window.Show();
            Pump();
            Assert.Equal(1, surface.Opacity);
            Assert.Equal(0, translation.Y);
            scroll.ScrollToVerticalOffset(80);
            Pump();
            var previousOffset = scroll.VerticalOffset;
            Assert.True(previousOffset > 0);

            Find<RadioButton>(window, "Nav_search").IsChecked = true;
            if (UiAnimationPolicy.Enabled)
            {
                Assert.True(general.IsVisible);
                Assert.False(search.IsVisible);
                Assert.False(scroll.IsHitTestVisible);
                Assert.Equal(previousOffset, scroll.VerticalOffset);
                time.Advance(35);
                Assert.InRange(translation.Y, 0.001, 13.999);
                Assert.InRange(surface.Opacity, 0.001, 0.999);
                if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                    Capture(window, $"settings-{(light ? "light" : "dark")}-content-exit.png");
                time.Advance(90);
                Assert.False(general.IsVisible);
                Assert.True(search.IsVisible);
                Assert.Equal(0, scroll.VerticalOffset);
                Assert.InRange(translation.Y, 0.001, 21.999);
                Assert.InRange(surface.Opacity, 0.001, 0.999);
                if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                    Capture(window, $"settings-{(light ? "light" : "dark")}-content-enter.png");
                var currentY = translation.Y;
                var currentOpacity = surface.Opacity;
                Find<RadioButton>(window, "Nav_music").IsChecked = true;
                Assert.Equal(currentY, translation.Y);
                Assert.Equal(currentOpacity, surface.Opacity);
                Find<RadioButton>(window, "Nav_about").IsChecked = true;
                Find<RadioButton>(window, "Nav_general").IsChecked = true;
                CompletePageTransition(window, time);
                Assert.True(general.IsVisible);
                Assert.False(search.IsVisible);
                Assert.False(Find<StackPanel>(window, "Page_music").IsVisible);
                Assert.False(Find<StackPanel>(window, "Page_about").IsVisible);
            }
            else
            {
                Assert.True(search.IsVisible);
                Assert.False(general.IsVisible);
            }
            Assert.Equal(1, surface.Opacity);
            Assert.Equal(0, translation.Y);
            Assert.Equal(0, ((TranslateTransform)Find<StackPanel>(window, "PageContent").RenderTransform).Y);
            Assert.True(scroll.IsHitTestVisible);
            Assert.Equal(KeyboardNavigationMode.Continue, KeyboardNavigation.GetTabNavigation(surface));

            Find<RadioButton>(window, "Nav_text").IsChecked = true;
            window.Hide();
            time.Advance(320);
            window.Show();
            Pump();
            Assert.True(Find<StackPanel>(window, "Page_text").IsVisible);
            Assert.Equal(1, surface.Opacity);
            Assert.Equal(0, translation.Y);
            Assert.True(scroll.IsHitTestVisible);
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            window.Close();
            time.Advance(320);
            Assert.Equal(1, surface.Opacity);
            Assert.Equal(0, translation.Y);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Mouse_side_buttons_walk_page_history_and_back_closes_a_dialog_first() => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            Find<RadioButton>(window, "Nav_search").IsChecked = true;
            AssertPage("search");
            var combo = Find<ComboBox>(window, "TextSearch");
            combo.IsDropDownOpen = true;
            Pump();
            SideButton(window, MouseButton.XButton1);
            Assert.False(combo.IsDropDownOpen);
            AssertPage("search");

            Assert.True(SideButton(window, MouseButton.XButton1));
            AssertPage("general");
            SideButton(window, MouseButton.XButton1);
            AssertPage("hotkeys");
            SideButton(window, MouseButton.XButton1);
            AssertPage("hotkeys");
            Assert.True(window.IsVisible);

            Assert.True(SideButton(window, MouseButton.XButton2));
            AssertPage("general");
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            SideButton(window, MouseButton.XButton2);
            AssertPage("music");

            Click(window, "reset");
            CompleteDialogTransition(window, time, open: true);
            SideButton(window, MouseButton.XButton2);
            Assert.Equal(1, Find<FrameworkElement>(window, "DialogMotionSurface").Opacity);
            SideButton(window, MouseButton.XButton1);
            CompleteDialogTransition(window, time, open: false);
            AssertPage("music");
            SideButton(window, MouseButton.XButton1);
            AssertPage("general");
        }
        finally { window.Close(); }

        void AssertPage(string page)
        {
            CompletePageTransition(window, time);
            Assert.True(Find<RadioButton>(window, "Nav_" + page).IsChecked);
            Assert.True(Find<StackPanel>(window, "Page_" + page).IsVisible);
        }
    });

    private static bool SideButton(Window window, MouseButton button)
    {
        window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = UIElement.PreviewMouseDownEvent });
        var release = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = UIElement.PreviewMouseUpEvent };
        window.RaiseEvent(release);
        return release.Handled;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shared_ripples_follow_settings_controls_pages_and_dialogs(bool light) => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(light).Window;
        try
        {
            window.Show();
            Pump();
            AdornerLayer Press(Control control)
            {
                Assert.True(ControlRippleHost.GetIsEnabled(control));
                control.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent,
                    Source = control,
                });
                window.UpdateLayout();
                var layer = AdornerLayer.GetAdornerLayer(control)!;
                if (UiAnimationPolicy.Enabled)
                {
                    var adorner = Assert.Single(layer.GetAdorners(control)!);
                    Assert.False(adorner.IsHitTestVisible);
                    var clip = Assert.IsType<RectangleGeometry>(adorner.Clip);
                    Assert.Equal(control.RenderSize, clip.Rect.Size);
                    var chrome = control.Template.FindName("Chrome", control) as Border;
                    if (chrome is not null) Assert.Equal(chrome.CornerRadius.TopLeft, clip.RadiusX);
                    var canvas = Assert.IsType<Canvas>(VisualTreeHelper.GetChild(adorner, 0));
                    var ellipse = Assert.Single(canvas.Children.OfType<System.Windows.Shapes.Ellipse>());
                    var brush = Assert.IsType<RadialGradientBrush>(ellipse.Fill);
                    var foreground = Assert.IsType<SolidColorBrush>(control.Foreground);
                    Assert.Equal(PluginPalette.WithAlpha(foreground.Color, 0.21), brush.GradientStops[0].Color);
                }
                return layer;
            }

            var navigation = Find<RadioButton>(window, "Nav_general");
            var navigationLayer = Press(navigation);
            navigation.IsChecked = true;
            CompletePageTransition(window, time);
            var toggle = Find<CheckBox>(window, "Launch");
            var pageLayer = Press(toggle);
            Assert.NotSame(navigationLayer, pageLayer);
            Assert.Contains(VisualChildren(Find<ScrollViewer>(window, "PageScroll")), child => ReferenceEquals(child, pageLayer));
            toggle.IsEnabled = false;
            Assert.Null(pageLayer.GetAdorners(toggle));
            toggle.IsEnabled = true;
            Press(toggle);
            var combo = Find<ComboBox>(window, "AppLanguage");
            Press(VisualChildren(combo).OfType<ToggleButton>().Single());
            Find<RadioButton>(window, "Nav_hotkeys").IsChecked = true;
            CompletePageTransition(window, time);
            Assert.Null(pageLayer.GetAdorners(toggle));

            var edit = LogicalChildren(window).OfType<Button>().Single(button => Equals(button.Tag, "edit"));
            Press(edit);
            Click(window, "edit");
            Pump();
            Assert.Null(pageLayer.GetAdorners(edit));
            Assert.Null(navigationLayer.GetAdorners(navigation));
            var cancel = LogicalChildren(window).OfType<Button>().Single(button => Equals(button.Tag, "cancel"));
            var dialogLayer = Press(cancel);
            Click(window, "cancel");
            CompleteDialogTransition(window, time, open: false);
            Pump();
            Assert.Null(dialogLayer.GetAdorners(cancel));
            Click(window, "edit");
            Pump();
            Press(cancel);
            Click(window, "cancel");
            CompleteDialogTransition(window, time, open: false);
            window.Close();
            Assert.Null(dialogLayer.GetAdorners(cancel));
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sidebar_selection_slides_and_retargets_from_its_current_position(bool light) => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(light).Window;
        try
        {
            window.Show();
            Pump();
            var host = Find<Grid>(window, "NavigationHost");
            var pill = Find<Border>(window, "NavigationSelection");
            var position = (TranslateTransform)pill.RenderTransform;
            TextBlock Label(string page, string name)
            {
                var item = Find<RadioButton>(window, "Nav_" + page);
                var label = ((Panel)item.Content).Children.OfType<ContentControl>().Single();
                return (TextBlock)label.Template.FindName(name, label);
            }
            void AssertLabel(string page, bool selected)
            {
                Assert.Equal(selected ? 0 : 1, Label(page, "RegularLabel").Opacity);
                Assert.Equal(selected ? 1 : 0, Label(page, "EmphasizedLabel").Opacity);
            }
            double Top(string page) => Find<RadioButton>(window, "Nav_" + page).TranslatePoint(new Point(), host).Y;
            AssertLabel("hotkeys", true);
            AssertLabel("general", false);
            Assert.Equal(Top("hotkeys"), position.Y, 1);
            Assert.False(pill.IsHitTestVisible);
            Assert.Equal(Find<RadioButton>(window, "Nav_hotkeys").ActualHeight, pill.Height);

            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            time.Advance(320);
            Assert.Equal(Top("general"), position.Y, 1);
            AssertLabel("general", true);
            var labelWidth = Label("general", "RegularLabel").ActualWidth;
            var labelOrigin = Label("general", "RegularLabel").TranslatePoint(new Point(), host);
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            Assert.True(Find<StackPanel>(window, UiAnimationPolicy.Enabled ? "Page_general" : "Page_music").IsVisible);
            if (SystemParameters.ClientAreaAnimation)
            {
                Assert.Equal(Top("general"), position.Y, 1);
                time.Advance(80);
                Assert.InRange(position.Y, Top("general") + 1, Top("music") - 1);
                Assert.InRange(Label("general", "RegularLabel").Opacity, 0.001, 0.999);
                Assert.InRange(Label("music", "EmphasizedLabel").Opacity, 0.001, 0.999);
                Assert.Equal(1, Label("music", "RegularLabel").Opacity + Label("music", "EmphasizedLabel").Opacity, 3);
                Assert.Equal(labelWidth, Label("general", "RegularLabel").ActualWidth);
                Assert.Equal(labelOrigin, Label("general", "RegularLabel").TranslatePoint(new Point(), host));
                if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                    Capture(window, $"settings-{(light ? "light" : "dark")}-navigation-moving.png");
                var before = position.Y;
                var weightBefore = Label("general", "RegularLabel").Opacity;
                Find<RadioButton>(window, "Nav_general").IsChecked = true;
                Assert.Equal(before, position.Y, 1);
                Assert.Equal(weightBefore, Label("general", "RegularLabel").Opacity, 3);
            }
            else
            {
                Assert.Equal(Top("music"), position.Y, 1);
                Find<RadioButton>(window, "Nav_general").IsChecked = true;
            }
            time.Advance(320);
            Assert.Equal(Top("general"), position.Y, 1);
            AssertLabel("general", true);
            AssertLabel("music", false);
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            time.Advance(320);
            Assert.Equal(Top("music"), position.Y, 1);
            AssertLabel("general", false);
            AssertLabel("music", true);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-navigation-selected.png");
            window.Width = window.MinWidth;
            Pump();
            Assert.Equal(host.ActualWidth, pill.ActualWidth, 1);
            Assert.Equal(Top("music"), position.Y, 1);
            Find<RadioButton>(window, "Nav_about").IsChecked = true;
            window.Hide();
            time.Advance(320);
            window.Show();
            time.Advance(320);
            Assert.Equal(Top("about"), position.Y, 1);
            AssertLabel("about", true);
            AssertLabel("music", false);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Long_dropdown_scrolls_smoothly_by_pixels_and_reveals_the_settings_scrollbar() => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(true).Window;
        try
        {
            Find<RadioButton>(window, "Nav_text").IsChecked = true;
            window.Show();
            CompletePageTransition(window, time);
            var combo = Find<ComboBox>(window, "TranslationLanguage");
            var scroll = (ScrollViewer)combo.Template.FindName("DropdownScroll", combo);
            combo.SelectedIndex = 0;
            combo.IsDropDownOpen = true;
            Pump();
            time.Advance(300);
            var bar = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
            Assert.False(scroll.CanContentScroll);
            Assert.True(scroll.ScrollableHeight > 280);
            Assert.Equal(0, scroll.VerticalOffset);
            Assert.Equal(0, bar.Opacity);

            var step = SystemParameters.WheelScrollLines < 0 ? scroll.ViewportHeight * 2 : SystemParameters.WheelScrollLines * 32.0;
            var wheel = Wheel(scroll, -120);
            if (!SystemParameters.ClientAreaAnimation || step == 0)
            {
                Assert.False(wheel.Handled);
                return;
            }
            Assert.True(wheel.Handled);
            time.Advance(70);
            Assert.InRange(scroll.VerticalOffset, 0.1, step - 0.1);
            Assert.Equal(0, Find<ScrollViewer>(window, "PageScroll").VerticalOffset);
            time.Advance(650);
            Pump();
            Assert.InRange(scroll.VerticalOffset, step - 1, step + 1);
            Assert.True(bar.Opacity > 0);
            Assert.True(bar.IsHitTestVisible);
            var thumb = ((Track)bar.Template.FindName("PART_Track", bar)).Thumb;
            Assert.Null(LayoutInformation.GetLayoutClip(thumb));
            Assert.True(thumb.RenderSize.Height >= thumb.MinHeight);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                SavePng((FrameworkElement)combo.Template.FindName("DropdownSurface", combo), "settings-light-dropdown-scroll.png");
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Wheel_scroll_moves_through_intermediate_positions_accumulates_and_reverses() => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(true).Window;
        try
        {
            window.Width = 960;
            window.Height = 590;
            window.Show();
            Find<RadioButton>(window, "Nav_about").IsChecked = true;
            CompletePageTransition(window, time);
            var scroll = Find<ScrollViewer>(window, "PageScroll");
            var translation = (TranslateTransform)Find<StackPanel>(window, "PageContent").RenderTransform;
            var step = SystemParameters.WheelScrollLines < 0 ? scroll.ViewportHeight * 2 : SystemParameters.WheelScrollLines * 32.0;
            var firstTarget = Math.Min(step, scroll.ScrollableHeight);
            var wheel = Wheel(scroll, -120);
            Assert.Equal(0, scroll.VerticalOffset);
            if (!SystemParameters.ClientAreaAnimation || step == 0)
            {
                Assert.False(wheel.Handled);
                return;
            }
            Assert.True(wheel.Handled);
            time.Advance(70);
            Assert.InRange(scroll.VerticalOffset, 0.1, firstTarget - 0.1);
            var intermediate = scroll.VerticalOffset;
            Assert.True(Wheel(scroll, -120).Handled);
            Assert.Equal(intermediate, scroll.VerticalOffset);
            time.Advance(70);
            Assert.True(scroll.VerticalOffset > intermediate);
            var beforeReverse = scroll.VerticalOffset;
            Assert.True(Wheel(scroll, 120).Handled);
            time.Advance(650);
            Assert.InRange(scroll.VerticalOffset, Math.Max(0, beforeReverse - step) - 1,
                Math.Max(0, beforeReverse - step) + 1);
            Assert.Equal(0, translation.Y);

            scroll.ScrollToTop();
            Pump();
            Wheel(scroll, -120);
            Wheel(scroll, -120);
            time.Advance(650);
            Assert.InRange(scroll.VerticalOffset, Math.Min(step * 2, scroll.ScrollableHeight) - 1,
                Math.Min(step * 2, scroll.ScrollableHeight) + 1);

            scroll.ScrollToTop();
            Pump();
            Wheel(scroll, -120);
            time.Advance(70);
            scroll.ScrollToVerticalOffset(110);
            Pump();
            time.Advance(250);
            Assert.Equal(110, scroll.VerticalOffset, 1);

            Wheel(scroll, -120);
            time.Advance(50);
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            time.Advance(250);
            Assert.Equal(0, scroll.VerticalOffset);
            Assert.Equal(0, translation.Y);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Overscroll_springs_at_both_edges_and_resets_on_navigation_and_hide() => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(true).Window;
        try
        {
            window.Width = 960;
            window.Height = 590;
            window.Show();
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            CompletePageTransition(window, time);
            var scroll = Find<ScrollViewer>(window, "PageScroll");
            var translation = (TranslateTransform)Find<StackPanel>(window, "PageContent").RenderTransform;
            var extent = scroll.ExtentHeight;
            var topWheel = Wheel(scroll, 120);
            time.Advance(90);
            if (!SystemParameters.ClientAreaAnimation)
            {
                Assert.False(topWheel.Handled);
                Assert.Equal(0, translation.Y);
                return;
            }
            Assert.True(topWheel.Handled);
            Assert.InRange(translation.Y, 1, 64);
            Assert.Equal(0, scroll.VerticalOffset);
            Assert.Equal(extent, scroll.ExtentHeight);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, "settings-bounce-top.png");
            time.Advance(1100);
            Assert.Equal(0, translation.Y);

            scroll.ScrollToBottom();
            Pump();
            var bottom = scroll.VerticalOffset;
            Assert.True(Wheel(scroll, -120).Handled);
            time.Advance(90);
            Assert.InRange(translation.Y, -64, -1);
            Assert.Equal(bottom, scroll.VerticalOffset);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, "settings-bounce-bottom.png");
            time.Advance(1100);
            Assert.Equal(0, translation.Y);

            Assert.True(Wheel(scroll, -120).Handled);
            time.Advance(50);
            Find<RadioButton>(window, "Nav_hotkeys").IsChecked = true;
            CompletePageTransition(window, time);
            Assert.Equal(0, translation.Y);
            Assert.False(Wheel(scroll, 120).Handled);

            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            CompletePageTransition(window, time);
            Assert.False(Wheel(Find<ComboBox>(window, "AppLanguage"), 120).Handled);
            scroll.ScrollToVerticalOffset(100);
            Pump();
            Assert.True(Wheel(scroll, 120).Handled);
            Assert.Equal(0, translation.Y);
            scroll.ScrollToTop();
            Pump();
            for (var i = 0; i < 10; i++) Wheel(scroll, 120);
            time.Advance(70);
            Assert.InRange(translation.Y, 1, 64);
            window.Hide();
            time.Advance(80);
            Assert.Equal(0, translation.Y);
            window.Show();
            Pump();
            Assert.Equal(0, translation.Y);
        }
        finally { window.Close(); }
    });

    private static MouseWheelEventArgs Wheel(UIElement target, int delta)
    {
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = Mouse.PreviewMouseWheelEvent,
        };
        target.RaiseEvent(args);
        return args;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Scrolling_uses_the_full_viewport_and_overlay_fades_without_reserving_space(bool light) => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView(light).Window;
        try
        {
            window.Width = 960;
            window.Height = 590;
            window.Show();
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            CompletePageTransition(window, time);
            var scroll = Find<ScrollViewer>(window, "PageScroll");
            var viewport = (ScrollContentPresenter)scroll.Template.FindName("PART_ScrollContentPresenter", scroll);
            var bar = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
            var pageWidth = Find<StackPanel>(window, "PageContent").ActualWidth;
            Assert.Equal(0, viewport.TranslatePoint(new Point(), scroll).Y, 1);
            Assert.Equal(scroll.ActualHeight, viewport.ActualHeight, 1);
            Assert.Equal(scroll.ActualWidth, viewport.ActualWidth, 1);
            Assert.False(bar.IsHitTestVisible);

            scroll.ScrollToVerticalOffset(100);
            Pump();
            Assert.True(bar.IsHitTestVisible);
            time.Advance(OverlayScrollbarPolicy.FadeInMilliseconds + 40);
            Assert.True(bar.Opacity > 0.9);
            Assert.Equal(OverlayScrollbarPolicy.TrackWidthPixels, bar.ActualWidth, LayoutRoundingTolerance(window));
            Assert.Equal(pageWidth, Find<StackPanel>(window, "PageContent").ActualWidth);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-general-middle.png");

            // The hide delay is a DispatcherTimer, which follows real time rather than the animation clock.
            Assert.True(DispatcherPump.Until(() => !bar.IsHitTestVisible));
            time.Advance(OverlayScrollbarPolicy.FadeOutMilliseconds);
            Assert.False(bar.IsHitTestVisible);
            Assert.Equal(0, bar.Opacity, 2);
            Assert.Equal(pageWidth, Find<StackPanel>(window, "PageContent").ActualWidth);
            scroll.ScrollToBottom();
            Pump();
            var translate = Find<CheckBox>(window, "ToolbarTranslate");
            var translateTop = translate.TranslatePoint(new Point(), scroll).Y;
            Assert.True(translateTop >= 0);
            Assert.True(translateTop + translate.ActualHeight < viewport.ActualHeight);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-general-bottom.png");

            var root = (FrameworkElement)window.Content;
            var corner = Find<Border>(window, "ContentSurface").TranslatePoint(new Point(1, 1), root);
            var bitmap = Render(root);
            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect((int)corner.X, (int)corner.Y, 1, 1), pixel, 4, 0);
            var background = PluginPalette.Settings(light).Sidebar;
            Assert.Equal(new[] { background.B, background.G, background.R, background.A }, pixel);

            Find<RadioButton>(window, "Nav_hotkeys").IsChecked = true;
            CompletePageTransition(window, time);
            Assert.Equal(0, scroll.ScrollableHeight);
            Assert.False(bar.IsHitTestVisible);
            Assert.Equal(0, bar.Opacity);
            Assert.Equal(pageWidth, Find<StackPanel>(window, "PageContent").ActualWidth);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Provider_and_shortcut_come_from_settings_save_changes_and_reload_on_activation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(TestSettings.Create(new AppSettings
        {
            HiddenSearchProviderIds = string.Empty,
            HotkeyGesture = "Win+Shift+A",
        }));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var summary = Find<TextBlock>(window, "ProviderMenuSummary");
            Assert.Equal("Google Lens · Yandex Images · trace.moe", summary.Text);
            Assert.Equal(["Win", "Shift", "A"], ShortcutLabels(window, "ShortcutKeys"));
            Assert.Equal(["Win", "Shift", "A"], ShortcutLabels(window, "HeroShortcutKeys"));

            var textSearch = Find<ComboBox>(window, "TextSearch");
            Assert.Equal(["Match image search", "Bing", "DuckDuckGo", "Google", "Kagi", "Qwant", "Startpage"],
                textSearch.Items.OfType<ComboBoxItem>().Select(item => (string)item.Content));
            Assert.Equal(0, textSearch.SelectedIndex);
            textSearch.SelectedIndex = 5;
            Assert.Equal("qwant", harness.Settings.Snapshot.TextSearchEngineId);
            harness.Settings.SetTextSearchEngine("kagi");

            harness.Settings.SetHiddenSearchProviders([SearchProviderIds.YandexImages]);
            harness.Settings.ChangeHotkey("Ctrl+Shift+K");
            typeof(Window).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [EventArgs.Empty]);
            Assert.Equal("Google Lens · trace.moe", summary.Text);
            Assert.Equal(4, textSearch.SelectedIndex);
            Assert.Equal(["Ctrl", "Shift", "K"], ShortcutLabels(window, "ShortcutKeys"));
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Recognition_language_lists_installed_packs_saves_them_and_refreshes_on_activation() => OnSta(time =>
    {
        IReadOnlyList<OcrLanguageOption> installed = [new("de-DE", "German"), new("en-US", "English")];
        var harness = new TestSettingsWindow(TestSettings.Create(new AppSettings { OcrLanguageTag = "en-US" }),
            ocrLanguages: new OcrLanguageCatalog(() => installed));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var ocrLanguage = Find<ComboBox>(window, "OcrLanguage");
            Assert.Equal(["Keyboard layout", "German", "English"],
                ocrLanguage.Items.OfType<ComboBoxItem>().Select(item => (string)item.Content));
            Assert.Equal(2, ocrLanguage.SelectedIndex);
            Assert.True(ocrLanguage.IsEnabled);
            Assert.Equal("Used to extract text from screen", Find<TextBlock>(window, "OcrLanguageSubtitle").Text);

            ocrLanguage.SelectedIndex = 1;
            Assert.Equal("de-DE", harness.Settings.Snapshot.OcrLanguageTag);
            ocrLanguage.SelectedIndex = 0;
            Assert.Equal(string.Empty, harness.Settings.Snapshot.OcrLanguageTag);

            Click(window, "ocr-languages");
            Assert.Equal(["ms-settings:regionlanguage"], harness.Opened);

            installed = [new("en-US", "English"), new("ja-JP", "Japanese")];
            harness.Settings.Apply(new SettingsEdits { OcrLanguageTag = "ja-JP" }).ThrowIfFailed("test update failed");
            Activate(window);
            Assert.Equal(["Keyboard layout", "English", "Japanese"],
                ocrLanguage.Items.OfType<ComboBoxItem>().Select(item => (string)item.Content));
            Assert.Equal(2, ocrLanguage.SelectedIndex);

            installed = [new("en-US", "English")];
            Activate(window);
            Assert.Equal(0, ocrLanguage.SelectedIndex);
            Assert.Equal("ja-JP", harness.Settings.Snapshot.OcrLanguageTag);

            installed = [];
            Activate(window);
            Assert.False(ocrLanguage.IsEnabled);
            Assert.Equal(0, ocrLanguage.SelectedIndex);
            Assert.Equal("No recognition languages are installed in Windows",
                Find<TextBlock>(window, "OcrLanguageSubtitle").Text);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void App_language_switches_the_open_window_and_later_strings_immediately() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(TestSettings.Create(new AppSettings { AppLanguageTag = "ru" }));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var appLanguage = Find<ComboBox>(window, "AppLanguage");
            var cleanup = Find<ComboBox>(window, "Cleanup");
            string[] Texts() => LogicalChildren(window).OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Equal(Visibility.Visible, Find<Border>(window, "AppLanguageRow").Visibility);
            Assert.Equal(["Как в системе", "English", "Русский"],
                appLanguage.Items.OfType<ComboBoxItem>().Select(item => (string)item.Content));
            Assert.Equal(2, appLanguage.SelectedIndex);
            Assert.Contains("Язык приложения", Texts());
            Assert.Equal("Каждые 28 дней", cleanup.SelectionBoxItem);

            appLanguage.SelectedIndex = 1;
            Assert.Equal("en", harness.Settings.Snapshot.AppLanguageTag);
            Assert.Contains("App language", Texts());
            Assert.DoesNotContain("Язык приложения", Texts());
            Assert.Equal("Match system", ((ComboBoxItem)appLanguage.Items[0]).Content);
            Assert.Equal("English", appLanguage.SelectionBoxItem);
            Assert.Equal("Every 28 days", cleanup.SelectionBoxItem);
            Assert.Equal("Keyboard layout", Find<ComboBox>(window, "OcrLanguage").SelectionBoxItem);
            Assert.Equal(Visibility.Collapsed, Find<Border>(window, "StatusBanner").Visibility);

            appLanguage.SelectedIndex = 2;
            Assert.Equal("Никогда", harness.Strings.SettingsPreviewText("never"));
            appLanguage.SelectedIndex = 0;
            Assert.Equal(string.Empty, harness.Settings.Snapshot.AppLanguageTag);
            Assert.Equal("Never", harness.Strings.SettingsPreviewText("never"));

            harness.Settings.SetAppLanguage("de").ThrowIfFailed("test update failed");
            Activate(window);
            Assert.Equal(0, appLanguage.SelectedIndex);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Dropdowns_trim_long_selected_labels_with_ellipsis_and_keep_popup_items_readable() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_text").IsChecked = true;
            time.Advance(300);
            var combo = Find<ComboBox>(window, "TranslationLanguage");
            var firstItem = (ComboBoxItem)combo.Items[0];
            firstItem.Content = "Match system (Русский)";
            combo.SelectedIndex = 0;
            window.UpdateLayout();

            var contentSite = (ContentPresenter)combo.Template.FindName("ContentSite", combo);
            var selectedText = Assert.IsType<TextBlock>(VisualTreeHelper.GetChild(contentSite, 0));
            Assert.Equal(TextTrimming.CharacterEllipsis, selectedText.TextTrimming);
            Assert.Equal(TextWrapping.NoWrap, selectedText.TextWrapping);
            Assert.True(selectedText.ActualWidth <= contentSite.ActualWidth + LayoutRoundingTolerance(window));

            combo.IsDropDownOpen = true;
            Pump();
            var surface = (FrameworkElement)combo.Template.FindName("DropdownSurface", combo);
            surface.UpdateLayout();
            var itemText = VisualChildren(firstItem).OfType<TextBlock>().Single();
            Assert.Equal(TextTrimming.CharacterEllipsis, itemText.TextTrimming);
            Assert.Equal(TextWrapping.NoWrap, itemText.TextWrapping);
            Assert.True(itemText.ActualWidth > selectedText.ActualWidth);
            Assert.True(surface.ActualWidth >= combo.ActualWidth);
            combo.IsDropDownOpen = false;
        }
        finally { window.Close(); }
    });

    [Fact]
    public void App_language_is_hidden_when_only_English_is_delivered() => OnSta(time =>
    {
        var languages = Path.Combine(TestOutputPaths.TempDirectory, "languages-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(languages);
        File.Copy(Path.Combine(new AppPaths().LanguagesDirectory, "en.xaml"), Path.Combine(languages, "en.xaml"));
        var window = new TestSettingsWindow(languagesDirectory: languages).CreateView().Window;
        try
        {
            window.Show();
            Assert.Equal(Visibility.Collapsed, Find<Border>(window, "AppLanguageRow").Visibility);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Failed_saves_restore_the_saved_selection() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(TestSettings.Create(save: _ => throw new IOException("disk unavailable")));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_search").IsChecked = true;
            CompletePageTransition(window, time);
            Click(window, "provider-menu");
            CompleteDialogTransition(window, time, open: true);
            var hide = ProviderRowButton(window, "ShownProviders", SearchProviderIds.TraceMoe, "Hide");
            hide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, hide));
            Assert.Equal(["Google", "trace.moe"], ProviderRows(window, "ShownProviders", "Label"));
            Assert.Equal(SearchProviderIds.YandexImages, harness.Settings.Snapshot.HiddenSearchProviderIds);
            Assert.Equal(TestUiStrings.English.StorageSaveFailed, Find<TextBlock>(window, "StatusText").Text);
            Click(window, "done");
            CompleteDialogTransition(window, time, open: false);

            var textSearch = Find<ComboBox>(window, "TextSearch");
            textSearch.SelectedIndex = 2;
            Assert.Equal(0, textSearch.SelectedIndex);
            Assert.Equal(TextSearchEngines.MatchImageSearch, harness.Settings.Snapshot.TextSearchEngineId);
            Assert.Equal(TestUiStrings.English.StorageSaveFailed, Find<TextBlock>(window, "StatusText").Text);

            var ocrLanguage = Find<ComboBox>(window, "OcrLanguage");
            ocrLanguage.SelectedIndex = 1;
            Assert.Equal(0, ocrLanguage.SelectedIndex);
            Assert.Equal(string.Empty, harness.Settings.Snapshot.OcrLanguageTag);

            var ignoreFullscreen = Find<CheckBox>(window, "IgnoreFullscreen");
            ignoreFullscreen.IsChecked = false;
            Assert.True(ignoreFullscreen.IsChecked);
            Assert.True(harness.Settings.Snapshot.IgnoreHotkeyInFullscreen);

            var ask = Find<CheckBox>(window, "ToolbarAsk");
            ask.IsChecked = false;
            Assert.True(ask.IsChecked);
            Assert.Equal(SelectionToolbarAction.None, harness.Settings.Snapshot.HiddenToolbarActions);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Reset_restores_saved_settings_and_preview_controls_only_after_confirmation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(TestSettings.Create(new AppSettings
        {
            SearchProviderId = SearchProviderIds.YandexImages,
            HiddenSearchProviderIds = SearchProviderIds.TraceMoe,
            TextSearchEngineId = "bing",
            TextSearchInBuiltInBrowser = true,
            OcrLanguageTag = "de-DE",
            AppLanguageTag = "ru",
            TranslationLanguageTag = "ja",
            IgnoreHotkeyInFullscreen = false,
            OverlayZoom = false,
            OverlayPen = false,
            ScanQrCodes = false,
            CloudTextRecognition = true,
            BrowserDataCleanupDays = 0,
            HotkeyGesture = "Ctrl+Shift+K",
            SaveMusicHistory = false,
            MusicHistoryRetentionDays = 7,
        }));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var launch = Find<CheckBox>(window, "Launch");
            var textSearch = Find<ComboBox>(window, "TextSearch");
            Assert.Equal(1, textSearch.SelectedIndex);
            textSearch.SelectedIndex = 3;
            Assert.Equal("google", harness.Settings.Snapshot.TextSearchEngineId);
            launch.IsChecked = false;
            Find<CheckBox>(window, "ToolbarAsk").IsChecked = false;
            Find<RadioButton>(window, "Nav_search").IsChecked = true;
            Find<RadioButton>(window, "Nav_general").IsChecked = true;
            Assert.False(launch.IsChecked);

            Find<RadioButton>(window, "Nav_about").IsChecked = true;
            Click(window, "reset");
            Assert.Equal(Visibility.Visible, Find<Border>(window, "DialogLayer").Visibility);
            Assert.False(Find<Grid>(window, "Workspace").IsEnabled);
            Click(window, "cancel");
            CompleteDialogTransition(window, time, open: false);
            Assert.Equal(SearchProviderIds.YandexImages, harness.Settings.Snapshot.SearchProviderId);
            Assert.Equal(3, textSearch.SelectedIndex);

            Click(window, "reset");
            Click(window, "confirm-reset");
            CompleteDialogTransition(window, time, open: false);
            var defaults = new AppSettings();
            Assert.Equal(defaults.SearchProviderId, harness.Settings.Snapshot.SearchProviderId);
            Assert.Equal(defaults.TextSearchEngineId, harness.Settings.Snapshot.TextSearchEngineId);
            Assert.False(harness.Settings.Snapshot.TextSearchInBuiltInBrowser);
            Assert.False(Find<CheckBox>(window, "TextSearchBrowser").IsChecked);
            Assert.Equal(defaults.OcrLanguageTag, harness.Settings.Snapshot.OcrLanguageTag);
            Assert.True(harness.Settings.Snapshot.IgnoreHotkeyInFullscreen);
            Assert.True(Find<CheckBox>(window, "IgnoreFullscreen").IsChecked);
            Assert.True(harness.Settings.Snapshot.OverlayZoom);
            Assert.True(Find<CheckBox>(window, "OverlayZoom").IsChecked);
            Assert.True(harness.Settings.Snapshot.OverlayPen);
            Assert.True(Find<CheckBox>(window, "OverlayPen").IsChecked);
            Assert.True(harness.Settings.Snapshot.ScanQrCodes);
            Assert.True(Find<CheckBox>(window, "ScanQrCodes").IsChecked);
            Assert.False(harness.Settings.Snapshot.CloudTextRecognition);
            Assert.False(Find<CheckBox>(window, "CloudTextRecognition").IsChecked);
            Assert.Equal(28, harness.Settings.Snapshot.BrowserDataCleanupDays);
            Assert.Equal(0, Find<ComboBox>(window, "Cleanup").SelectedIndex);
            Assert.Equal(0, Find<ComboBox>(window, "OcrLanguage").SelectedIndex);
            Assert.Equal(defaults.TranslationLanguageTag, harness.Settings.Snapshot.TranslationLanguageTag);
            Assert.Equal(0, Find<ComboBox>(window, "TranslationLanguage").SelectedIndex);
            Assert.Equal(defaults.AppLanguageTag, harness.Settings.Snapshot.AppLanguageTag);
            Assert.Equal(0, Find<ComboBox>(window, "AppLanguage").SelectedIndex);
            Assert.Equal(defaults.HotkeyGesture, harness.Settings.Snapshot.HotkeyGesture);
            Assert.Equal(defaults.HiddenSearchProviderIds, harness.Settings.Snapshot.HiddenSearchProviderIds);
            Assert.Equal("Google Lens · trace.moe", Find<TextBlock>(window, "ProviderMenuSummary").Text);
            Assert.Equal(["Ctrl", "Alt", "Space"], ShortcutLabels(window, "ShortcutKeys"));
            Assert.False(launch.IsChecked);
            Assert.False(harness.Startup.Registration.IsEnabled);
            Assert.Equal(0, textSearch.SelectedIndex);
            Assert.True(Find<CheckBox>(window, "ToolbarAsk").IsChecked);
            Assert.Equal(SelectionToolbarAction.None, harness.Settings.Snapshot.HiddenToolbarActions);
            Assert.True(harness.Settings.Snapshot.SaveMusicHistory);
            Assert.True(Find<CheckBox>(window, "SaveHistory").IsChecked);
            Assert.Equal(defaults.MusicHistoryRetentionDays, harness.Settings.Snapshot.MusicHistoryRetentionDays);
            Assert.Equal(1, Find<ComboBox>(window, "HistoryRetention").SelectedIndex);
            Assert.Equal(Visibility.Visible, Find<FrameworkElement>(window, "HistoryRetentionRow").Visibility);
            Assert.True(Find<Grid>(window, "Workspace").IsEnabled);
            Assert.Equal(TestUiStrings.English.SettingsResetDone, Find<TextBlock>(window, "StatusText").Text);

            Find<RadioButton>(window, "Nav_hotkeys").IsChecked = true;
            Click(window, "edit");
            Assert.False(Find<Button>(window, "SaveShortcut").IsEnabled);
            Click(window, "cancel");
            CompleteDialogTransition(window, time, open: false);
        }
        finally { window.Close(); }

        var fresh = harness.CreateView().Window;
        Assert.False(Find<CheckBox>(fresh, "Launch").IsChecked);
        Assert.Equal("Google Lens · trace.moe", Find<TextBlock>(fresh, "ProviderMenuSummary").Text);
        fresh.Close();
    });

    [Theory]
    [InlineData("140.0.3485.54", "140.0.3485.54")]
    [InlineData(null, "Not installed")]
    public void About_shows_the_webview2_runtime_version(string? version, string expected) => OnSta(time =>
    {
        var window = new TestSettingsWindow(webViewRuntimeVersion: version).CreateView().Window;
        try { Assert.Equal(expected, Find<TextBlock>(window, "RuntimeVersion").Text); }
        finally { window.Close(); }
    });

    [Fact]
    public void Translation_language_follows_the_system_until_another_one_is_chosen() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(culture: CultureInfo.GetCultureInfo("de-AT"));
        var window = harness.CreateView().Window;
        try
        {
            var target = Find<ComboBox>(window, "TranslationLanguage");
            var items = target.Items.OfType<ComboBoxItem>().ToArray();
            Assert.Equal(0, target.SelectedIndex);
            Assert.Equal($"Match system ({new Windows.Globalization.Language("de").DisplayName})", items[0].Content);
            Assert.Equal(193, items.Length);
            Assert.All(items.Skip(1), item => Assert.NotEqual(item.Tag, item.Content));
            Assert.Equal("Kurdish (Kurmanji)", items.Single(item => Equals(item.Tag, "ku")).Content);

            target.SelectedItem = items.Single(item => Equals(item.Tag, "ja"));
            Assert.Equal("ja", harness.Settings.Snapshot.TranslationLanguageTag);
        }
        finally { window.Close(); }

        var fresh = harness.CreateView().Window;
        try { Assert.Equal("ja", ((ComboBoxItem)Find<ComboBox>(fresh, "TranslationLanguage").SelectedItem).Tag); }
        finally { fresh.Close(); }
    });

    [Fact]
    public void Browser_data_cleanup_comes_from_settings_and_saves_changes() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(TestSettings.Create(new AppSettings { BrowserDataCleanupDays = 56 }));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var cleanup = Find<ComboBox>(window, "Cleanup");
            Assert.Equal(["Every 28 days", "Every 56 days", "Never"],
                cleanup.Items.OfType<ComboBoxItem>().Select(item => (string)item.Content));
            Assert.Equal(1, cleanup.SelectedIndex);
            cleanup.SelectedIndex = 2;
            Assert.Equal(0, harness.Settings.Snapshot.BrowserDataCleanupDays);
            cleanup.SelectedIndex = 0;
            Assert.Equal(28, harness.Settings.Snapshot.BrowserDataCleanupDays);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Toolbar_toggles_come_from_settings_save_changes_and_reload_on_activation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(TestSettings.Create(new AppSettings
        {
            HiddenToolbarActions = SelectionToolbarAction.Copy,
        }));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            bool?[] Toggles() => [.. new[] { "ToolbarAsk", "ToolbarCopy", "ToolbarSave", "ToolbarTranslate" }
                .Select(name => Find<CheckBox>(window, name).IsChecked)];
            Assert.Equal([true, false, true, true], Toggles());

            Find<CheckBox>(window, "ToolbarAsk").IsChecked = false;
            Find<CheckBox>(window, "ToolbarTranslate").IsChecked = false;
            Find<CheckBox>(window, "ToolbarCopy").IsChecked = true;
            Assert.Equal(SelectionToolbarAction.Ask | SelectionToolbarAction.Translate,
                harness.Settings.Snapshot.HiddenToolbarActions);

            harness.Settings.SetHiddenToolbarActions(SelectionToolbarAction.Save).ThrowIfFailed("test update failed");
            Activate(window);
            Assert.Equal([true, true, false, true], Toggles());
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Text_search_browser_comes_from_settings_saves_changes_and_reloads_on_activation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var builtIn = Find<CheckBox>(window, "TextSearchBrowser");
            Assert.False(builtIn.IsChecked);
            builtIn.IsChecked = true;
            Assert.True(harness.Settings.Snapshot.TextSearchInBuiltInBrowser);
            builtIn.IsChecked = false;
            Assert.False(harness.Settings.Snapshot.TextSearchInBuiltInBrowser);

            var textSearch = Find<ComboBox>(window, "TextSearch");
            ComboBoxItem Kagi() => textSearch.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, TextSearchEngines.Kagi));
            Assert.Equal(Visibility.Visible, Kagi().Visibility);
            textSearch.SelectedItem = Kagi();
            builtIn.IsChecked = true;
            Assert.Equal(TextSearchEngines.MatchImageSearch, harness.Settings.Snapshot.TextSearchEngineId);
            Assert.Equal(0, textSearch.SelectedIndex);
            Assert.Equal(Visibility.Collapsed, Kagi().Visibility);
            Assert.False(Kagi().IsEnabled);
            var cleanup = Find<ComboBox>(window, "Cleanup");
            cleanup.SelectedItem = cleanup.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, BrowserDataCleanup.Never));
            Assert.Equal(Visibility.Visible, Kagi().Visibility);
            textSearch.SelectedItem = Kagi();
            cleanup.SelectedIndex = 0;
            Assert.Equal(TextSearchEngines.MatchImageSearch, harness.Settings.Snapshot.TextSearchEngineId);
            Assert.Equal(Visibility.Collapsed, Kagi().Visibility);
            builtIn.IsChecked = false;
            Assert.Equal(Visibility.Visible, Kagi().Visibility);

            harness.Settings.SetTextSearchInBuiltInBrowser(true).ThrowIfFailed("test update failed");
            Activate(window);
            Assert.True(builtIn.IsChecked);
            Assert.Equal(Visibility.Collapsed, Kagi().Visibility);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Ignore_in_fullscreen_comes_from_settings_saves_changes_and_reloads_on_activation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(TestSettings.Create(new AppSettings { IgnoreHotkeyInFullscreen = false }));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var ignoreFullscreen = Find<CheckBox>(window, "IgnoreFullscreen");
            Assert.False(ignoreFullscreen.IsChecked);
            ignoreFullscreen.IsChecked = true;
            Assert.True(harness.Settings.Snapshot.IgnoreHotkeyInFullscreen);
            ignoreFullscreen.IsChecked = false;
            Assert.False(harness.Settings.Snapshot.IgnoreHotkeyInFullscreen);

            harness.Settings.SetIgnoreHotkeyInFullscreen(true).ThrowIfFailed("test update failed");
            Activate(window);
            Assert.True(ignoreFullscreen.IsChecked);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Scan_qr_codes_is_on_by_default_saves_changes_and_reloads_on_activation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var scan = Find<CheckBox>(window, "ScanQrCodes");
            Assert.True(scan.IsChecked);
            scan.IsChecked = false;
            Assert.False(harness.Settings.Snapshot.ScanQrCodes);
            Assert.False(SearchSessionOptions.From(harness.Settings.Snapshot,
                new CircleToSearch.TextRecognition.OcrLanguageCatalog([]),
                System.Globalization.CultureInfo.InvariantCulture).ScanQrCodes);

            harness.Settings.SetScanQrCodes(true).ThrowIfFailed("test update failed");
            Activate(window);
            Assert.True(scan.IsChecked);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Cloud_text_recognition_is_off_by_default_and_turning_it_on_reaches_the_overlay_options() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_text").IsChecked = true;
            time.Advance(400);
            var cloud = Find<CheckBox>(window, "CloudTextRecognition");
            var ocrLanguageRow = Find<FrameworkElement>(window, "OcrLanguageRow");
            Assert.False(cloud.IsChecked);
            Assert.Equal(Visibility.Visible, ocrLanguageRow.Visibility);
            cloud.IsChecked = true;
            time.Advance(400);
            Assert.True(harness.Settings.Snapshot.CloudTextRecognition);
            Assert.Equal(Visibility.Collapsed, ocrLanguageRow.Visibility);
            Assert.True(SearchSessionOptions.From(harness.Settings.Snapshot,
                new CircleToSearch.TextRecognition.OcrLanguageCatalog([]),
                System.Globalization.CultureInfo.InvariantCulture).CloudTextRecognition);

            harness.Settings.SetCloudTextRecognition(false).ThrowIfFailed("test update failed");
            Activate(window);
            time.Advance(400);
            Assert.False(cloud.IsChecked);
            Assert.Equal(Visibility.Visible, ocrLanguageRow.Visibility);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Ocr_language_row_starts_collapsed_when_cloud_text_recognition_is_enabled() => OnSta(_ =>
    {
        var window = new TestSettingsWindow(TestSettings.Create(new AppSettings { CloudTextRecognition = true }))
            .CreateView().Window;
        try
        {
            Assert.Equal(Visibility.Collapsed, Find<FrameworkElement>(window, "OcrLanguageRow").Visibility);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Overlay_zoom_is_on_by_default_and_turning_it_off_reaches_the_overlay_options() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var zoom = Find<CheckBox>(window, "OverlayZoom");
            Assert.True(zoom.IsChecked);
            Assert.True(SearchSessionOptions.From(harness.Settings.Snapshot,
                new CircleToSearch.TextRecognition.OcrLanguageCatalog([]),
                System.Globalization.CultureInfo.InvariantCulture).Zoom);
            zoom.IsChecked = false;
            Assert.False(harness.Settings.Snapshot.OverlayZoom);
            Assert.False(SearchSessionOptions.From(harness.Settings.Snapshot,
                new CircleToSearch.TextRecognition.OcrLanguageCatalog([]),
                System.Globalization.CultureInfo.InvariantCulture).Zoom);

            harness.Settings.SetOverlayZoom(true).ThrowIfFailed("test update failed");
            Activate(window);
            Assert.True(zoom.IsChecked);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Overlay_pen_is_on_by_default_and_turning_it_off_reaches_the_overlay_options() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var pen = Find<CheckBox>(window, "OverlayPen");
            Assert.True(pen.IsChecked);
            Assert.True(SearchSessionOptions.From(harness.Settings.Snapshot,
                new CircleToSearch.TextRecognition.OcrLanguageCatalog([]),
                System.Globalization.CultureInfo.InvariantCulture).Pen);
            pen.IsChecked = false;
            Assert.False(harness.Settings.Snapshot.OverlayPen);
            Assert.False(SearchSessionOptions.From(harness.Settings.Snapshot,
                new CircleToSearch.TextRecognition.OcrLanguageCatalog([]),
                System.Globalization.CultureInfo.InvariantCulture).Pen);

            harness.Settings.SetOverlayPen(true).ThrowIfFailed("test update failed");
            Activate(window);
            Assert.True(pen.IsChecked);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Launch_toggle_comes_from_the_startup_entry_saves_changes_and_reloads_on_activation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow(launchAtStartup: false);
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var launch = Find<CheckBox>(window, "Launch");
            Assert.False(launch.IsChecked);
            launch.IsChecked = true;
            Assert.True(harness.Startup.Registration.IsEnabled);
            launch.IsChecked = false;
            Assert.Null(harness.Startup.RunValue);

            launch.IsChecked = true;
            harness.Startup.SetTaskManagerState(enabled: false);
            Activate(window);
            Assert.False(launch.IsChecked);
            Assert.NotNull(harness.Startup.RunValue);
            launch.IsChecked = true;
            Assert.True(harness.Startup.Registration.IsEnabled);

            harness.Startup.RunValue = null;
            Activate(window);
            Assert.False(launch.IsChecked);
            using (harness.Startup.DenyWrites())
                launch.IsChecked = true;
            Assert.False(launch.IsChecked);
            Assert.Equal(TestUiStrings.English.SettingsPreviewText("launch_failed"), Find<TextBlock>(window, "StatusText").Text);
        }
        finally
        {
            window.Close();
            harness.Startup.Dispose();
        }
    });

    [Fact]
    public void Music_shows_the_default_output_device_and_refreshes_on_activation() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var output = Find<TextBlock>(window, "AudioOutput");
            Assert.Equal("Speakers (Test Audio)", output.Text);
            Assert.Equal("Speakers (Test Audio)", output.ToolTip);

            harness.AudioOutputName = "Headphones (USB Audio)";
            Activate(window);
            Assert.Equal("Headphones (USB Audio)", output.Text);

            harness.AudioOutputName = null;
            Activate(window);
            Assert.Equal("No output device", output.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void About_shows_the_version_from_the_project_file() => OnSta(time =>
    {
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(TestOutputPaths.RepoDirectory, "CircleFlow.csproj"));
        var version = Assert.Single(project.Descendants("Version")).Value;
        var window = new TestSettingsWindow().CreateView().Window;
        try { Assert.Equal("v" + version, Find<TextBlock>(window, "AppVersion").Text); }
        finally { window.Close(); }
    });

    [Fact]
    public void About_actions_open_project_links_and_application_folders() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            foreach (var tag in new[] { "github", "feedback", "license", "donate", "folder", "logs" })
                Click(window, tag);
            Assert.Equal(
                [ProjectSupport.RepositoryUrl, ProjectSupport.FeedbackUrl, harness.Paths.LicensesDirectory,
                    ProjectSupport.ProjectUrl, harness.Paths.DataDirectory, harness.Paths.LogsDirectory],
                harness.Opened);
            Assert.Empty(harness.Notifier.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Check_for_updates_shows_progress_then_each_outcome() => OnSta(time =>
    {
        TaskCompletionSource<UpdateCheckOutcome>? pending = null;
        var harness = new TestSettingsWindow(checkForUpdates: () => (pending = new()).Task);
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            var button = LogicalChildren(window).OfType<Button>().Single(button => Equals(button.Tag, "check-updates"));
            var status = Find<TextBlock>(window, "StatusText");
            foreach (var (outcome, key) in new[]
            {
                (UpdateCheckOutcome.UpToDate, "updates_current"), (UpdateCheckOutcome.Offered, "updates_available"),
                (UpdateCheckOutcome.Installing, "updates_installing"), (UpdateCheckOutcome.Failed, "updates_failed"),
            })
            {
                Click(window, "check-updates");
                Assert.False(button.IsEnabled);
                Assert.Equal(harness.Strings.SettingsPreviewText("updates_checking"), status.Text);
                pending!.SetResult(outcome);
                Assert.True(DispatcherPump.Until(() => button.IsEnabled));
                Assert.Equal(harness.Strings.SettingsPreviewText(key), status.Text);
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Status_banner_fades_in_and_out_and_reverses_from_where_it_is() => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView().Window;
        try
        {
            window.Show();
            Pump();
            var banner = Find<Border>(window, "StatusBanner");
            var translation = (TranslateTransform)banner.RenderTransform;
            Click(window, "check-updates");
            Assert.Equal(Visibility.Visible, banner.Visibility);
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(60);
                Assert.InRange(banner.Opacity, 0.001, 0.999);
                Assert.InRange(translation.Y, 0.001, 7.999);
            }
            time.Advance(240);
            Assert.Equal(1, banner.Opacity);
            Assert.Equal(0, translation.Y);

            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(60);
                Assert.Equal(Visibility.Visible, banner.Visibility);
                var opacity = banner.Opacity;
                Assert.InRange(opacity, 0.001, 0.999);
                Click(window, "check-updates");
                Assert.Equal(opacity, banner.Opacity);
                time.Advance(40);
                Assert.True(banner.Opacity > opacity);
                time.Advance(240);
                Assert.Equal(1, banner.Opacity);
                Find<RadioButton>(window, "Nav_general").IsChecked = true;
            }
            time.Advance(240);
            Assert.Equal(Visibility.Collapsed, banner.Visibility);
            Assert.Equal(0, banner.Opacity);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Check_for_updates_explains_that_a_copy_without_the_updater_cannot_update() => OnSta(time =>
    {
        var window = new TestSettingsWindow().CreateView().Window;
        try
        {
            window.Show();
            Click(window, "check-updates");
            Assert.Equal(TestUiStrings.English.SettingsPreviewText("updates_unavailable"),
                Find<TextBlock>(window, "StatusText").Text);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void All_pages_resolve_xaml_resources_and_render_at_default_and_minimum_size(bool light) => OnSta(time =>
    {
        var view = new TestSettingsWindow().CreateView(light);
        var window = view.Window;
        var bindingErrors = new StringWriter();
        using var listener = new TextWriterTraceListener(bindingErrors);
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        try
        {
            window.Show();
            foreach (var size in new[] { new Size(window.Width, window.Height), new Size(window.MinWidth, window.MinHeight) })
            {
                var width = size.Width;
                window.Width = width;
                window.Height = size.Height;
                foreach (var page in new[] { "general", "hotkeys", "search", "text", "music", "about" })
                {
                    Find<RadioButton>(window, "Nav_" + page).IsChecked = true;
                    CompletePageTransition(window, time);
                    window.UpdateLayout();
                    var content = Find<StackPanel>(window, "Page_" + page);
                    Assert.True(content.IsVisible);
                    Assert.All(content.Children.OfType<TextBlock>(), text => Assert.False(string.IsNullOrWhiteSpace(text.Text)));
                    Assert.All(VisualChildren(content).OfType<Control>(), control =>
                    {
                        if (control is ComboBox or TextBox or CheckBox)
                            Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(control)));
                    });
                    Assert.All(VisualChildren(content).OfType<TextBlock>(), text =>
                    {
                        if (text.Text.Length == 0) return;
                        var right = text.TranslatePoint(new Point(text.ActualWidth, 0), content).X;
                        Assert.True(right <= content.ActualWidth + 1, $"{page}: '{text.Text}' overflows at {width}");
                    });
                    if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                        Capture(window, $"settings-{(light ? "light" : "dark")}-{page}-{width}.png");
                }
            }
            Find<ScrollViewer>(window, "PageScroll").ScrollToBottom();
            Pump();
            Assert.True(Find<ScrollViewer>(window, "PageScroll").VerticalOffset > 0);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-about-bottom.png");
            Click(window, "reset");
            CompleteDialogTransition(window, time, open: true);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-reset-dialog.png");
            Click(window, "cancel");
            CompleteDialogTransition(window, time, open: false);
            Find<RadioButton>(window, "Nav_hotkeys").IsChecked = true;
            Click(window, "edit");
            CompleteDialogTransition(window, time, open: true);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-shortcut-dialog.png");
            Click(window, "cancel");
            CompleteDialogTransition(window, time, open: false);
            listener.Flush();
            Assert.Equal(string.Empty, bindingErrors.ToString());
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            window.Close();
        }
    });

    [Fact]
    public void Three_clicks_on_the_version_reveal_developer_settings_that_open_onboarding_the_test_browser_and_notifications() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView(light: false).Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_about").IsChecked = true;
            CompletePageTransition(window, time);
            var developer = Find<RadioButton>(window, "Nav_developer");
            var version = Find<TextBlock>(window, "AppVersion");
            foreach (var clicks in new[] { 1, 2 })
            {
                ClickText(version, clicks);
                Assert.Equal(Visibility.Collapsed, developer.Visibility);
            }
            ClickText(version, 3);
            Assert.Equal(Visibility.Visible, developer.Visibility);
            Assert.Equal(TestUiStrings.English.SettingsPreviewText("developer_unlocked"), Find<TextBlock>(window, "StatusText").Text);

            developer.IsChecked = true;
            CompletePageTransition(window, time);
            Assert.True(Find<FrameworkElement>(window, "Page_developer").IsVisible);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1") Capture(window, "settings-dark-developer.png");
            Click(window, "show-onboarding");
            Assert.Equal(1, harness.OnboardingRequests);
            Click(window, "test-browser");
            Assert.Equal(1, harness.TestBrowserRequests);
            Click(window, "test-notifications");
            Assert.Equal(1, harness.TestNotificationRequests);
        }
        finally { window.Close(); }

        var reopened = harness.CreateView(light: false).Window;
        try { Assert.Equal(Visibility.Visible, Find<RadioButton>(reopened, "Nav_developer").Visibility); }
        finally { reopened.Close(); }
        Assert.Equal(Visibility.Collapsed, Find<RadioButton>(new TestSettingsWindow().CreateView().Window, "Nav_developer").Visibility);
    });

    [Fact]
    public void Music_history_groups_tracks_by_day_filters_them_and_copies_or_opens_a_track() => OnSta(time =>
    {
        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var harness = new TestSettingsWindow();
        RecordTrack(harness, "Nightcall", "Kavinsky", TimeSpan.FromDays(3));
        RecordTrack(harness, "Midnight City", "M83", TimeSpan.FromHours(5), genre: "Electronic");
        RecordTrack(harness, "Blinding Lights", "The Weeknd", TimeSpan.FromHours(2), shazamUrl: "https://www.shazam.com/track/1");
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            CompletePageTransition(window, time);
            var days = Find<ItemsControl>(window, "HistoryDays");
            Assert.Equal(["Today", "Saturday, September 26"], DayHeaders(days));
            var times = new[] { 14, 11, 16 }.Select(hour => new DateTime(2026, 9, 29, hour, 40, 0).ToString("t", CultureInfo.CurrentCulture)).ToArray();
            days.UpdateLayout();
            Assert.Equal(times, VisualChildren(days).OfType<TextBlock>().Select(text => text.Text).Where(times.Contains));
            Assert.True(Find<FrameworkElement>(window, "HistoryToolbar").IsVisible);
            Assert.False(Find<FrameworkElement>(window, "HistoryEmpty").IsVisible);
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
            {
                Find<ScrollViewer>(window, "PageScroll").ScrollToBottom();
                Pump();
                Capture(window, "settings-music-history.png");
            }

            var search = Find<TextBox>(window, "HistorySearch");
            var placeholder = (TextBlock)search.Template.FindName("Placeholder", search);
            var caret = search.GetRectFromCharacterIndex(0);
            var hint = placeholder.TranslatePoint(new Point(placeholder.Padding.Left, 0), search);
            // The caret is not snapped to device pixels, the placeholder is.
            Assert.Equal(hint.X, caret.X, 0.5 + LayoutRoundingTolerance(window));
            Assert.Equal(hint.Y, caret.Y, 0.5 + LayoutRoundingTolerance(window));
            search.Text = "KAVIN";
            Assert.Equal(["Saturday, September 26"], DayHeaders(days));
            search.Text = "zzz";
            window.UpdateLayout();
            Assert.Empty(DayHeaders(days));
            Assert.True(Find<FrameworkElement>(window, "HistoryNoMatch").IsVisible);
            Assert.Equal("Nothing matches \"zzz\"", Find<TextBlock>(window, "HistoryNoMatchText").Text);
            search.Text = string.Empty;
            window.UpdateLayout();
            Assert.False(Find<FrameworkElement>(window, "HistoryNoMatch").IsVisible);

            var actions = VisualChildren(days).OfType<StackPanel>().First(panel => panel.Name == "Actions");
            Assert.Equal(0, actions.Opacity);
            var firstCopy = RowButtons(days, "history-copy")[0];
            window.Activate();
            // Keyboard focus needs the test window in the foreground, which another app can take.
            if (firstCopy.Focus() && window.IsActive)
            {
                if (UiAnimationPolicy.Enabled)
                {
                    time.Advance(48);
                    Assert.InRange(actions.Opacity, 0.001, 0.999);
                }
                Assert.True(time.AdvanceUntil(() => actions.Opacity == 1), "The row actions did not fade in.");
                search.Focus();
                Assert.True(time.AdvanceUntil(() => actions.Opacity == 0), "The row actions did not fade out.");
                firstCopy.Focus();
                Assert.True(time.AdvanceUntil(() => actions.Opacity == 1), "The row actions did not fade in again.");
                search.Focus();
                Assert.True(time.AdvanceUntil(() => actions.Opacity == 0), "The row actions did not fade out again.");
            }

            var copy = RowButtons(days, "history-copy");
            var open = RowButtons(days, "history-open");
            Assert.Equal([Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed], open.Select(button => button.Visibility));
            Assert.All(copy, button => Assert.Equal(TestUiStrings.English.CopyTrackInfo, button.ToolTip));
            copy[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, copy[1]));
            Assert.Equal(["Midnight City - M83"], harness.Clipboard);
            Assert.Equal(TestUiStrings.English.CopiedText("Midnight City - M83"), Find<TextBlock>(window, "StatusText").Text);
            open[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, open[0]));
            Assert.Equal(["https://www.shazam.com/track/1"], harness.Opened);

            var rows = days.ItemsSource;
            Activate(window);
            Assert.Same(rows, days.ItemsSource);
            harness.Time.Now = harness.Time.Now.AddDays(1);
            Activate(window);
            Assert.Equal(["Yesterday", "Saturday, September 26"], DayHeaders(days));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Turning_off_saved_tracks_folds_the_retention_row_and_history_away_and_back() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        RecordTrack(harness, "Blinding Lights", "The Weeknd", TimeSpan.FromHours(2));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            CompletePageTransition(window, time);
            var toggle = Find<CheckBox>(window, "SaveHistory");
            var row = Find<FrameworkElement>(window, "HistoryRetentionRow");
            var content = Find<FrameworkElement>(window, "HistoryContent");
            // DesiredSize is the space a section takes; ActualHeight keeps the unclipped size while it folds.
            var rowHeight = row.DesiredSize.Height;
            var contentHeight = content.DesiredSize.Height;
            Assert.True(rowHeight > 0 && contentHeight > 0);

            toggle.IsChecked = false;
            Assert.False(harness.Settings.Snapshot.SaveMusicHistory);
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(100);
                window.UpdateLayout();
                Assert.InRange(row.DesiredSize.Height, 1, rowHeight - 1);
                Assert.InRange(content.DesiredSize.Height, 1, contentHeight - 1);
                Assert.InRange(content.Opacity, 0.001, 0.999);
                var height = content.DesiredSize.Height;
                toggle.IsChecked = true;
                window.UpdateLayout();
                Assert.Equal(height, content.DesiredSize.Height, 1);
                toggle.IsChecked = false;
            }
            Assert.True(time.AdvanceUntil(() => row.Visibility == Visibility.Collapsed && content.Visibility == Visibility.Collapsed),
                "The history did not fold away.");
            Assert.Single(harness.History.Entries);

            toggle.IsChecked = true;
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(100);
                window.UpdateLayout();
                Assert.InRange(content.DesiredSize.Height, 1, contentHeight - 1);
            }
            Assert.True(time.AdvanceUntil(() => content.Opacity == 1 && double.IsNaN(content.Height) && double.IsNaN(row.Height)),
                "The history did not unfold.");
            window.UpdateLayout();
            Assert.Equal(rowHeight, row.DesiredSize.Height, 1);
            Assert.Equal(contentHeight, content.DesiredSize.Height, 1);
        }
        finally { window.Close(); }

        var off = new TestSettingsWindow(TestSettings.Create(new AppSettings { SaveMusicHistory = false })).CreateView().Window;
        Assert.Equal(Visibility.Collapsed, Find<FrameworkElement>(off, "HistoryRetentionRow").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<FrameworkElement>(off, "HistoryContent").Visibility);
        off.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Provider_menu_dialog_moves_providers_between_shown_and_hidden_and_always_keeps_Google_Lens(bool light) =>
        OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        var window = harness.CreateView(light).Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_search").IsChecked = true;
            CompletePageTransition(window, time);
            Click(window, "provider-menu");
            CompleteDialogTransition(window, time, open: true);
            window.UpdateLayout();
            Assert.True(Find<StackPanel>(window, "ProviderMenuDialog").IsVisible);
            Assert.False(Find<StackPanel>(window, "ShortcutDialog").IsVisible);
            Assert.True(Find<Button>(window, "DoneDialog").IsVisible);
            Assert.False(Find<Button>(window, "CancelDialog").IsVisible);
            Assert.Equal(["Google", "trace.moe"], ProviderRows(window, "ShownProviders", "Label"));
            Assert.Equal(["Google Lens", "Anime scene search engine"], ProviderRows(window, "ShownProviders", "Detail"));
            Assert.Equal(["Yandex"], ProviderRows(window, "HiddenProviders", "Label"));
            Assert.Equal(["Yandex Images"], ProviderRows(window, "HiddenProviders", "Detail"));
            Assert.False(ProviderRowButton(window, "ShownProviders", SearchProviderIds.GoogleLens, "Hide").IsVisible);
            Assert.True(ProviderRowElement(window, "ShownProviders", SearchProviderIds.GoogleLens, "AlwaysShown").IsVisible);
            var dialog = Find<Border>(window, "DialogCard");
            Assert.True(dialog.ActualHeight < dialog.MaxHeight, $"The dialog is {dialog.ActualHeight}px high.");
            if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                Capture(window, $"settings-{(light ? "light" : "dark")}-provider-menu.png");

            var hide = ProviderRowButton(window, "ShownProviders", SearchProviderIds.TraceMoe, "Hide");
            var showYandex = ProviderRowButton(window, "HiddenProviders", SearchProviderIds.YandexImages, "Show");
            Assert.Equal(hide.ActualHeight, showYandex.ActualHeight, 2 * LayoutRoundingTolerance(window));
            Assert.Equal("Hide trace.moe", System.Windows.Automation.AutomationProperties.GetName(hide));
            var leaving = ProviderRow(window, "ShownProviders", SearchProviderIds.TraceMoe);
            var arriving = ProviderRow(window, "HiddenProviders", SearchProviderIds.TraceMoe);
            var rowHeight = leaving.ActualHeight;
            hide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, hide));
            Assert.Equal("yandex-images,trace-moe", harness.Settings.Snapshot.HiddenSearchProviderIds);
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(100);
                window.UpdateLayout();
                Assert.InRange(leaving.ActualHeight, 1, rowHeight - 1);
                Assert.InRange(arriving.ActualHeight, 1, rowHeight - 1);
                if (Environment.GetEnvironmentVariable("CTS_SETTINGS_PREVIEW") == "1")
                    Capture(window, $"settings-{(light ? "light" : "dark")}-provider-menu-moving.png");
            }
            SettleProviderMenu(window, time);
            Assert.Equal(rowHeight, arriving.ActualHeight, 1);
            Assert.Equal(["Google"], ProviderRows(window, "ShownProviders", "Label"));
            Assert.Equal(["Yandex", "trace.moe"], ProviderRows(window, "HiddenProviders", "Label"));
            Assert.Equal("Google Lens", Find<TextBlock>(window, "ProviderMenuSummary").Text);
            Assert.Same(ProviderRowButton(window, "HiddenProviders", SearchProviderIds.TraceMoe, "Show"),
                FocusManager.GetFocusedElement(window));

            var tallDialog = dialog.ActualHeight;
            foreach (var id in new[] { SearchProviderIds.YandexImages, SearchProviderIds.TraceMoe })
            {
                var show = ProviderRowButton(window, "HiddenProviders", id, "Show");
                show.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, show));
            }
            var midDialog = double.NaN;
            if (UiAnimationPolicy.Enabled)
            {
                time.Advance(100);
                window.UpdateLayout();
                midDialog = dialog.ActualHeight;
            }
            SettleProviderMenu(window, time);
            Assert.True(dialog.ActualHeight < tallDialog - 20, $"The dialog stayed {dialog.ActualHeight}px high.");
            if (UiAnimationPolicy.Enabled) Assert.InRange(midDialog, dialog.ActualHeight + 1, tallDialog - 1);
            Assert.Equal(string.Empty, harness.Settings.Snapshot.HiddenSearchProviderIds);
            Assert.Equal(["Google", "Yandex", "trace.moe"], ProviderRows(window, "ShownProviders", "Label"));
            Assert.False(Find<FrameworkElement>(window, "HiddenProviderSection").IsVisible);
            Assert.Equal(Visibility.Visible, Find<Border>(window, "DialogLayer").Visibility);

            Click(window, "done");
            CompleteDialogTransition(window, time, open: false);
            Assert.True(Find<Grid>(window, "Workspace").IsEnabled);
            Click(window, "reset");
            Assert.True(Find<Button>(window, "CancelDialog").IsVisible);
            Assert.False(Find<Button>(window, "DoneDialog").IsVisible);
            Click(window, "confirm-reset");
            CompleteDialogTransition(window, time, open: false);
            Assert.Equal(new AppSettings().HiddenSearchProviderIds, harness.Settings.Snapshot.HiddenSearchProviderIds);
        }
        finally { window.Close(); }
    });

    private static string[] ProviderRows(Window window, string list, string property) =>
    [
        .. Find<Panel>(window, list).Children.OfType<ContentPresenter>()
            .Where(row => row.Visibility == Visibility.Visible)
            .Select(row => (string)row.Content.GetType().GetProperty(property)!.GetValue(row.Content)!),
    ];

    private static ContentPresenter ProviderRow(Window window, string list, string providerId) =>
        Find<Panel>(window, list).Children.OfType<ContentPresenter>()
            .Single(row => Equals(row.Content.GetType().GetProperty("Id")!.GetValue(row.Content), providerId));

    private static FrameworkElement ProviderRowElement(Window window, string list, string providerId, string name)
    {
        var row = ProviderRow(window, list, providerId);
        row.ApplyTemplate();
        return (FrameworkElement)row.ContentTemplate.FindName(name, row);
    }

    private static void SettleProviderMenu(Window window, ManualAnimationClock time)
    {
        FrameworkElement[] folding =
        [
            .. new[] { "ShownProviders", "HiddenProviders" }
                .SelectMany(list => Find<Panel>(window, list).Children.OfType<FrameworkElement>()),
            Find<FrameworkElement>(window, "HiddenProviderSection"),
        ];
        Assert.True(time.AdvanceUntil(() => folding.All(element => double.IsNaN(element.Height))),
            "The provider rows did not settle.");
        window.UpdateLayout();
    }

    private static Button ProviderRowButton(Window window, string list, string providerId, string name) =>
        (Button)ProviderRowElement(window, list, providerId, name);

    [Fact]
    public void Clearing_the_music_history_asks_first_and_new_tracks_appear_while_the_window_is_open() => OnSta(time =>
    {
        var harness = new TestSettingsWindow();
        RecordTrack(harness, "Blinding Lights", "The Weeknd", TimeSpan.FromHours(2));
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            CompletePageTransition(window, time);
            Click(window, "clear-history");
            Assert.True(Find<StackPanel>(window, "ClearHistoryDialog").IsVisible);
            Assert.False(Find<StackPanel>(window, "ResetDialog").IsVisible);
            Assert.True(Find<Button>(window, "ConfirmClearHistory").IsVisible);
            Click(window, "cancel");
            CompleteDialogTransition(window, time, open: false);
            Assert.Single(harness.History.Entries);

            Click(window, "clear-history");
            Click(window, "confirm-clear-history");
            CompleteDialogTransition(window, time, open: false);
            Assert.Empty(harness.History.Entries);
            Assert.True(Find<FrameworkElement>(window, "HistoryEmpty").IsVisible);
            Assert.False(Find<FrameworkElement>(window, "HistoryToolbar").IsVisible);

            RecordTrack(harness, "Midnight City", "M83", TimeSpan.Zero);
            window.UpdateLayout();
            Assert.False(Find<FrameworkElement>(window, "HistoryEmpty").IsVisible);
            Assert.Equal(["Today"], DayHeaders(Find<ItemsControl>(window, "HistoryDays")));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Music_history_shows_a_cover_once_its_artwork_has_downloaded() => OnSta(time =>
    {
        var harness = new TestSettingsWindow { Images = TestRemoteImages.Serving(TestRemoteImages.Png(64, 64)) };
        RecordTrack(harness, "Nightcall", "Kavinsky", TimeSpan.FromHours(3));
        RecordTrack(harness, "Midnight City", "M83", TimeSpan.FromHours(2), coverUrl: "https://covers.test/m83.jpg");
        var window = harness.CreateView().Window;
        try
        {
            window.Show();
            Find<RadioButton>(window, "Nav_music").IsChecked = true;
            CompletePageTransition(window, time);
            var days = Find<ItemsControl>(window, "HistoryDays");
            Border[] Covers() => VisualChildren(days).OfType<Border>().Where(border => border.Name == "Cover").ToArray();

            Assert.True(time.AdvanceUntil(() => Covers().Count(cover => cover.IsVisible) == 1),
                "The downloaded cover did not appear.");
            var shown = Assert.Single(Covers(), cover => cover.IsVisible);
            Assert.IsAssignableFrom<BitmapSource>(Assert.IsType<ImageBrush>(shown.Background).ImageSource);
            Assert.Equal(2, Covers().Length);
        }
        finally { window.Close(); }
    });

    private static void RecordTrack(TestSettingsWindow harness, string title, string artist, TimeSpan ago,
        string? genre = null, string? shazamUrl = null, string? coverUrl = null)
    {
        var now = harness.Time.Now;
        harness.Time.Now = now - ago;
        harness.History.Record(new ShazamRecognition(title, artist, "Album", genre, null, coverUrl, shazamUrl));
        harness.Time.Now = now;
    }

    private static string[] DayHeaders(ItemsControl days) =>
        days.Items.Cast<object>().Select(day => (string)day.GetType().GetProperty("Label")!.GetValue(day)!).ToArray();

    private static Button[] RowButtons(ItemsControl days, string tag)
    {
        days.UpdateLayout();
        return VisualChildren(days).OfType<Button>().Where(button => Equals(button.Tag, tag)).ToArray();
    }

    private static void ClickText(TextBlock text, int clickCount)
    {
        var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
        typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(args, clickCount);
        text.RaiseEvent(args);
    }

    private static void PressKey(UIElement target, Key key, ModifierKeys modifiers, bool release = false) =>
        target.RaiseEvent(new KeyEventArgs(new TestKeyboard(modifiers), PresentationSource.FromVisual(target), 0, key)
        {
            RoutedEvent = release ? Keyboard.PreviewKeyUpEvent : Keyboard.PreviewKeyDownEvent,
        });

    // Keyboard.PrimaryDevice reads the real keys, so a test could not hold Ctrl or Alt without it.
    private sealed class TestKeyboard(ModifierKeys modifiers) : KeyboardDevice(InputManager.Current)
    {
        protected override KeyStates GetKeyStatesFromSystem(Key key) => key switch
        {
            Key.LeftCtrl when modifiers.HasFlag(ModifierKeys.Control) => KeyStates.Down,
            Key.LeftAlt when modifiers.HasFlag(ModifierKeys.Alt) => KeyStates.Down,
            Key.LeftShift when modifiers.HasFlag(ModifierKeys.Shift) => KeyStates.Down,
            _ => KeyStates.None,
        };
    }

    private static string[] ShortcutLabels(Window window, string name) =>
        Find<ItemsControl>(window, name).Items.Cast<object>()
            .Select(item => (string)item.GetType().GetProperty("Label")!.GetValue(item)!).ToArray();

    private static T Find<T>(Window window, string name) where T : FrameworkElement => (T)window.FindName(name);

    private static void Activate(Window window) =>
        typeof(Window).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [EventArgs.Empty]);

    private static void Click(Window window, string tag)
    {
        var button = LogicalChildren(window).OfType<Button>().Single(button => Equals(button.Tag, tag));
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static void Capture(Window window, string filename)
    {
        var root = (FrameworkElement)window.Content;
        SavePng(root, filename);
    }

    private static void CompletePageTransition(Window window, ManualAnimationClock time)
    {
        Pump();
        var scroll = Find<ScrollViewer>(window, "PageScroll");
        Assert.True(time.AdvanceUntil(() => scroll.IsHitTestVisible), "The content transition did not finish.");
        Pump();
    }

    private static void CompleteDialogTransition(Window window, ManualAnimationClock time, bool open)
    {
        Pump();
        var surface = Find<FrameworkElement>(window, "DialogMotionSurface");
        var layer = Find<Border>(window, "DialogLayer");
        Assert.True(time.AdvanceUntil(() => open ? surface.Opacity == 1 : layer.Visibility == Visibility.Collapsed),
            "The dialog transition did not finish.");
    }

}
