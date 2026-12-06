using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CircleToSearch.Capture;
using CircleToSearch.Capture.OverlayInteractions;
using CircleToSearch.Interop;
using CircleToSearch.Search;
using CircleToSearch.TextRecognition;
using CircleToSearch.Translation;
using Xunit;
using GdiBitmap = System.Drawing.Bitmap;
using GdiRectangle = System.Drawing.Rectangle;
using GdiSize = System.Drawing.Size;

namespace CircleToSearch.Tests;

[Trait("Category", "Slow")]
public sealed class ImageSelectionTests
{
    // Far from the default selection and its toolbar.
    private static readonly Point EmptyPoint = new(600, 380);

    [SkippableFact]
    public void Renders_image_action_previews()
    {
        TestSwitches.Require("CTS_IMAGE_SELECTION_PREVIEW");
        Run(() =>
        {
            using var h = new Harness();
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                context.DrawRectangle(Brushes.LightSlateGray, null, new Rect(0, 0, 640, 400));
                context.DrawRoundedRectangle(Brushes.WhiteSmoke, null, new Rect(32, 32, 576, 336), 12, 12);
                context.DrawText(new FormattedText("A sample document", System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 24, Brushes.Black, 1), new Point(64, 62));
                context.DrawText(new FormattedText("Select this image to search, copy, save or translate.",
                    System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 17, Brushes.DimGray, 1), new Point(64, 120));
                context.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(64, 175, 220, 145));
                context.DrawRectangle(Brushes.Gainsboro, null, new Rect(308, 175, 260, 145));
            }
            var source = new RenderTargetBitmap(640, 400, 96, 96, PixelFormats.Pbgra32);
            source.Render(drawing);
            source.Freeze();
            h.Window.VisualState.Selection.Screenshot.Source = source;
            h.Select(new Point(54, 106), new Point(575, 150));
            DispatcherPump.For(300);
            Capture(h, "image-selection-actions.png");
            Click(h.Actions.TranslateButton);
            var request = h.Commands.OfType<ScreenTranslationRequested>().Last();
            h.Window.ShowTranslation(new ScreenTranslationResult(request.RequestId, request.Image));
            DispatcherPump.For(300);
            Capture(h, "image-selection-show-original.png");
            h.Escape();
            h.Escape();
            h.Type("How many ounces in a cup?");
            DispatcherPump.For(300);
            Capture(h, "image-selection-ask-bare.png");
            Click(h.Actions.AskPrompt.Attachment!.Root);
            DispatcherPump.For(300);
            Capture(h, "image-selection-ask-screen.png");
        });
    }

    private static void Capture(Harness h, string name)
    {
        var root = h.Window.VisualState.Root;
        root.UpdateLayout();
        var output = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5),
            144, 144, PixelFormats.Pbgra32);
        output.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(output));
        Directory.CreateDirectory(TestOutputPaths.TempDirectory);
        using var file = File.Create(Path.Combine(TestOutputPaths.TempDirectory, name));
        encoder.Save(file);
    }

    [Fact]
    public void Right_click_is_rejected_as_too_small_and_drag_keeps_frame_with_five_actions() => Run(() =>
    {
        using var h = new Harness();
        h.RightClick();
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
        Assert.Empty(h.Commands);
        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Window.VisualState.Selection.InputSurface.IsMouseCaptured);
        Assert.Equal(TestUiStrings.English.SelectionTooSmall, h.ToastText());
        h.Select();
        Assert.Empty(h.Commands);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Assert.Equal(new[] { "Search", "Copy", "Save", "Translate", "Ask" },
            new[] { h.Actions.SearchButton, h.Actions.CopyButton, h.Actions.SaveButton, h.Actions.TranslateButton,
                    h.Actions.AskButton }
                .Select(AutomationProperties.GetName));
        h.RightClick(h.ToolbarCenter());
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Empty(h.Commands);
    });

    [Fact]
    public void Right_click_outside_an_open_selection_only_warns_and_keeps_it() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        Click(h.Actions.AskButton);

        h.RightClick(EmptyPoint);

        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.False(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
        Assert.Equal(TestUiStrings.English.SelectionTooSmall, h.ToastText());
        Assert.Equal([typeof(AskDraftStarted)], h.Commands.Select(command => command.GetType()));
    });

    [Fact]
    public void Right_click_outside_a_text_selection_only_warns_and_keeps_it() => Run(() =>
    {
        var word = new GdiRectangle(300, 200, 60, 20);
        using var h = new Harness(ocr: new ImmediateRecognizer(new OcrDocument("en", new GdiSize(640, 400),
            [new OcrLine(0, 0, word, [new OcrWord(0, 0, 0, "hello", word)])])));
        WpfUi.PumpUntil(() => h.HoverShowsText(new Point(310, 210)), "OCR delivery timed out.");
        h.LeftDrag(new Point(310, 210), new Point(350, 210));
        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);

        h.RightClick(EmptyPoint);

        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.Equal(TestUiStrings.English.SelectionTooSmall, h.ToastText());
    });

    [Fact]
    public void Right_click_keeps_a_shown_translation() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Translate();
        var mode = h.Window.Mode;
        var translated = h.Window.VisualState.Selection.Screenshot.Source;

        h.RightClick(EmptyPoint);

        Assert.Equal(mode, h.Window.Mode);
        Assert.Same(translated, h.Window.VisualState.Selection.Screenshot.Source);
        Assert.True(h.Actions.Toolbar.IsOpen);
    });

    [Fact]
    public void Escape_during_a_pending_right_press_releases_the_pointer() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.RightDown(EmptyPoint);
        Assert.True(h.Window.VisualState.Selection.InputSurface.IsMouseCaptured);

        h.Escape();

        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Window.VisualState.Selection.InputSurface.IsMouseCaptured);
        h.LeftDrag(new Point(300, 200), new Point(420, 300));
        Assert.Single(h.Commands.OfType<VisualSelection>());
    });

    [Fact]
    public void Hidden_actions_are_left_out_of_the_toolbar_and_search_stays() => Run(() =>
    {
        using var h = new Harness(hiddenActions: SelectionToolbarAction.Ask | SelectionToolbarAction.Save);
        h.Select();
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Equal(new[] { Visibility.Visible, Visibility.Visible, Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed },
            new[] { h.Actions.SearchButton, h.Actions.CopyButton, h.Actions.SaveButton, h.Actions.TranslateButton,
                    h.Actions.AskButton }
                .Select(button => button.Visibility));
    });

    [Fact]
    public void Enter_searches_the_image_selection() => Run(() =>
    {
        using var h = new Harness();
        h.Select();

        h.Key(h.Window, Key.Enter, Keyboard.PreviewKeyDownEvent);

        Assert.Single(h.Commands.OfType<VisualSelection>());
    });

    [Fact]
    public void Ctrl_shortcuts_copy_save_and_translate_the_image_selection() => Run(() =>
    {
        using (var h = new Harness())
        {
            h.Select();
            Assert.True(h.Window.TryHandleShortcut(Key.T, ModifierKeys.Control));
            var request = Assert.Single(h.Commands.OfType<ScreenTranslationRequested>());
            Assert.False(h.Window.TryHandleShortcut(Key.C, ModifierKeys.Control));
            h.Window.ShowTranslation(new ScreenTranslationResult(request.RequestId, Solid(30, 20, Colors.Red)));
            h.Window.UpdateLayout();
            Assert.True(h.Window.TryHandleShortcut(Key.C, ModifierKeys.Control));
            Assert.NotNull(h.Copied);
        }
        using (var h = new Harness())
        {
            h.Select();
            Assert.False(h.Window.TryHandleShortcut(Key.S, ModifierKeys.None));
            Assert.False(h.Window.TryHandleShortcut(Key.B, ModifierKeys.Control));
            Assert.True(h.Window.TryHandleShortcut(Key.S, ModifierKeys.Control));
            Assert.Single(h.Commands.OfType<SaveSelectedImage>());
        }
    });

    [Fact]
    public void Shortcuts_of_hidden_actions_do_nothing() => Run(() =>
    {
        using var h = new Harness(hiddenActions: SelectionToolbarAction.Save | SelectionToolbarAction.Ask);
        h.Select();

        Assert.False(h.Window.TryHandleShortcut(Key.S, ModifierKeys.Control));
        h.Type("w");

        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.Empty(h.Commands);
    });

    [Fact]
    public void Typing_over_the_toolbar_opens_ask_with_the_typed_text() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Type(" ");
        Assert.False(h.Actions.Toolbar.IsPromptOpen);

        h.Type("w");

        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.Equal("w", h.Actions.AskPrompt.Input.Text);
        Assert.Equal(1, h.Actions.AskPrompt.Input.CaretIndex);
        Assert.Equal([typeof(AskDraftStarted), typeof(AskImageAttached)],
            h.Commands.Select(command => command.GetType()));
    });

    [Fact]
    public void Typing_into_an_open_question_that_lost_focus_continues_it() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Type("w");
        var input = h.Actions.AskPrompt.Input;
        Assert.True(h.Actions.AskPrompt.SendButton.Focus());
        Assert.False(input.IsKeyboardFocused);

        h.Type(" ");

        Assert.Equal("w ", input.Text);
        Assert.True(input.IsKeyboardFocused);
        Assert.Equal(input.Text.Length, input.CaretIndex);
    });

    [Fact]
    public void Keys_typed_into_the_question_are_not_shortcuts() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Type("w");
        Assert.True(h.Actions.AskPrompt.Input.IsKeyboardFocused);

        h.Key(h.Window, Key.Enter, Keyboard.PreviewKeyDownEvent);
        h.Key(h.Window, Key.D3, Keyboard.PreviewKeyDownEvent);
        h.Type("x");

        Assert.Empty(h.Commands.OfType<VisualSelection>());
        Assert.Empty(h.Commands.OfType<ScreenTranslationRequested>());
        Assert.Equal("w", h.Actions.AskPrompt.Input.Text);
    });

    [Fact]
    public void Enter_belongs_to_a_button_reached_with_tab_until_the_next_click() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Key(h.Window, Key.Tab, Keyboard.PreviewKeyDownEvent);
        Assert.True(h.Actions.CopyButton.Focus());

        h.Key(h.Window, Key.Enter, Keyboard.PreviewKeyDownEvent);
        Assert.Empty(h.Commands.OfType<VisualSelection>());

        h.Window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle)
        { RoutedEvent = Mouse.PreviewMouseDownEvent });
        h.Key(h.Window, Key.Enter, Keyboard.PreviewKeyDownEvent);
        Assert.Single(h.Commands.OfType<VisualSelection>());
    });

    [Fact]
    public void Enter_is_not_taken_by_a_focused_button_of_the_faded_out_tray() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Key(h.Window, Key.Tab, Keyboard.PreviewKeyDownEvent);
        Assert.True(h.Window.VisualState.Music.Button.Focus());

        h.Key(h.Window, Key.Enter, Keyboard.PreviewKeyDownEvent);

        Assert.Single(h.Commands.OfType<VisualSelection>());
    });

    [Fact]
    public void Enter_searches_selected_text() => Run(() =>
    {
        var word = new GdiRectangle(300, 200, 60, 20);
        using var h = new Harness(ocr: new ImmediateRecognizer(new OcrDocument("en", new GdiSize(640, 400),
            [new OcrLine(0, 0, word, [new OcrWord(0, 0, 0, "hello", word)])])));
        WpfUi.PumpUntil(() => h.HoverShowsText(new Point(310, 210)), "OCR delivery timed out.");
        h.LeftDrag(new Point(310, 210), new Point(350, 210));

        h.Key(h.Window, Key.Enter, Keyboard.PreviewKeyDownEvent);

        Assert.Equal("hello", Assert.Single(h.Commands.OfType<SearchSelectedText>()).Text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ask_submits_trimmed_question_with_visible_pixels(bool pressEnter) => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Translate();
        var before = h.Commands.Count;
        Click(h.Actions.AskButton);
        var prompt = h.Actions.AskPrompt;
        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.Same(prompt.Root, h.Actions.Toolbar.Surface.Child);
        Assert.False(prompt.SendButton.IsEnabled);
        Assert.IsType<AskDraftStarted>(Assert.Single(h.Commands.Skip(before)));

        prompt.Input.Text = " ";
        prompt.Input.Text = "  What is red?  ";
        var attached = Assert.Single(h.Commands.OfType<AskImageAttached>());
        Assert.Equal(255, attached.Selection.FrozenFrame.GetPixel(attached.Selection.Bounds.X,
            attached.Selection.Bounds.Y).R);
        Assert.True(prompt.SendButton.IsEnabled);
        if (pressEnter) h.Key(prompt.Input, Key.Enter, Keyboard.KeyDownEvent);
        else Click(prompt.SendButton);

        var asked = Assert.Single(h.Commands.OfType<AskAboutSelection>());
        Assert.Equal("What is red?", asked.Question);
        Assert.Null(asked.Selection);
        Assert.False(h.Actions.Toolbar.IsOpen);
        Click(prompt.SendButton);
        Assert.Single(h.Commands.OfType<AskAboutSelection>());
        Assert.Empty(h.Commands.OfType<AskDraftCanceled>());
    });

    [Fact]
    public void Escape_returns_from_ask_prompt_to_actions_and_blank_question_is_ignored() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        Click(h.Actions.AskButton);
        var prompt = h.Actions.AskPrompt;
        prompt.Input.Text = "   ";
        h.Key(prompt.Input, Key.Enter, Keyboard.KeyDownEvent);
        Assert.Empty(h.Commands.OfType<AskAboutSelection>());

        h.Escape();

        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.Empty(prompt.Input.Text);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
        Assert.Equal([typeof(AskDraftStarted), typeof(AskImageAttached), typeof(AskDraftCanceled)],
            h.Commands.Select(command => command.GetType()));
        h.Escape();
        Assert.False(h.Actions.Toolbar.IsOpen);
        h.Escape();
        Assert.Single(h.Commands.OfType<CancelSession>());
    });

    [Fact]
    public void Escape_dismisses_image_selection_and_restores_action_tray() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        Assert.False(h.Window.VisualState.Actions.Tray.IsHitTestVisible);

        h.Escape();

        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.True(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Assert.True(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
        Assert.Empty(h.Commands);
        h.Escape();
        Assert.Single(h.Commands.OfType<CancelSession>());
    });

    [Fact]
    public void Keyboard_layout_reaches_the_ask_prompt_tag_at_start_and_on_switch() => Run(() =>
    {
        var actual = PromptLanguageTag.CodeFor(KeyboardInputLanguageSource.TagFromLayout(NativeMethods.GetKeyboardLayout(0)));
        var initialTag = actual == "DE" ? "fr-FR" : "de-DE";
        using var h = new Harness(inputLanguage: new KeyboardLanguageSnapshot(0, initialTag));
        var tag = h.Actions.AskPrompt.LanguageTag;
        Assert.Equal(PromptLanguageTag.CodeFor(initialTag), tag.Label);
        if (actual is null) return;

        SendMessage(new WindowInteropHelper(h.Window).Handle, NativeMethods.WM_INPUTLANGCHANGE, 0, 0);

        Assert.Equal(actual, tag.Label);
    });

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, nint wParam, nint lParam);

    // The overlay starts on this machine's real keyboard layout, so each test first moves OCR to a known one.
    [Theory]
    [InlineData("de-DE", true)]
    [InlineData("en-US", false)]
    public void Layout_switch_in_ask_prompt_reaches_ocr_only_after_closing_it_with_a_new_layout(
        string finalTag, bool feedbackExpected) => Run(() =>
    {
        using var h = new Harness();
        var languageChanged = TestUiStrings.English.OcrLanguageChanged(CultureInfo.GetCultureInfo("de-DE").NativeName);
        h.Controllers!.ImageText.OnInputLanguageChanged("en-US");
        h.Select();
        Click(h.Actions.AskButton);

        h.Controllers.ImageText.OnInputLanguageChanged("de-DE");
        if (finalTag != "de-DE") h.Controllers.ImageText.OnInputLanguageChanged(finalTag);
        Assert.DoesNotContain(languageChanged, h.ToastTexts());

        h.Escape();
        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.Equal(feedbackExpected, h.ToastTexts().Contains(languageChanged));
    });

    [Fact]
    public void Translation_into_a_language_windows_cannot_recognize_explains_why_its_text_is_not_selectable() => Run(() =>
    {
        using var h = new Harness(translationTarget: "rom",
            ocrLanguages: new OcrLanguageCatalog([new("en-US", "English")]));
        h.Select();

        h.Translate();

        var language = CircleToSearch.Translation.TranslationLanguages.DisplayName("rom", TestUiStrings.English);
        Assert.Contains(TestUiStrings.English.TranslatedTextUnselectable(language), h.ToastTexts());
        Assert.DoesNotContain(h.ToastTexts(), text => text.StartsWith("Text recognition is unavailable", StringComparison.Ordinal));
    });

    [Fact]
    public void Translation_into_the_system_language_names_it_without_the_region() => Run(() =>
    {
        using var h = new Harness(translationTarget: "pt-BR",
            ocrLanguages: new OcrLanguageCatalog([new("en-US", "English")]));
        h.Select();

        h.Translate();

        var language = CircleToSearch.Translation.TranslationLanguages.DisplayName("pt", TestUiStrings.English);
        Assert.Contains(TestUiStrings.English.TranslatedTextUnselectable(language), h.ToastTexts());
    });

    [Theory]
    [InlineData("no", "nb-NO")]
    [InlineData("sr", "sr-Cyrl-RS")]
    [InlineData("iw", "he-IL")]
    public void Translated_text_uses_the_installed_recognizer_for_a_google_code(string target, string installed) => Run(() =>
    {
        using var h = new Harness(translationTarget: target,
            ocrLanguages: new OcrLanguageCatalog([new("en-US", "English"), new(installed, installed)]));
        h.Select();

        h.Translate();

        var language = CircleToSearch.Translation.TranslationLanguages.DisplayName(target, TestUiStrings.English);
        Assert.DoesNotContain(TestUiStrings.English.TranslatedTextUnselectable(language), h.ToastTexts());
    });

    [Fact]
    public void New_lasso_from_an_ask_prompt_with_a_switched_layout_still_completes() => Run(() =>
    {
        using var h = new Harness();
        var languageChanged = TestUiStrings.English.OcrLanguageChanged(CultureInfo.GetCultureInfo("de-DE").NativeName);
        h.Controllers!.ImageText.OnInputLanguageChanged("en-US");
        h.Select();
        Click(h.Actions.AskButton);
        h.Controllers.ImageText.OnInputLanguageChanged("de-DE");

        h.Select(new Point(20, 200), new Point(45, 225));

        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Contains(languageChanged, h.ToastTexts());
    });

    [Fact]
    public void Layout_switch_before_sending_a_question_does_not_reach_ocr() => Run(() =>
    {
        using var h = new Harness();
        var languageChanged = TestUiStrings.English.OcrLanguageChanged(CultureInfo.GetCultureInfo("de-DE").NativeName);
        h.Controllers!.ImageText.OnInputLanguageChanged("en-US");
        h.Select();
        Click(h.Actions.AskButton);
        h.Controllers.ImageText.OnInputLanguageChanged("de-DE");
        h.Actions.AskPrompt.Input.Text = "Что это?";

        h.Key(h.Actions.AskPrompt.Input, Key.Enter, Keyboard.KeyDownEvent);
        Assert.Single(h.Commands.OfType<AskAboutSelection>());
        Assert.DoesNotContain(languageChanged, h.ToastTexts());
        h.Window.CloseFromSession();

        Assert.DoesNotContain(languageChanged, h.ToastTexts());
    });

    // Sending normally closes the overlay; if it stays open, OCR must not keep holding the old language.
    [Fact]
    public void Layout_switched_for_a_sent_question_reaches_ocr_once_the_prompt_closes_in_an_open_overlay() => Run(() =>
    {
        using var h = new Harness();
        var german = TestUiStrings.English.OcrLanguageChanged(CultureInfo.GetCultureInfo("de-DE").NativeName);
        var french = TestUiStrings.English.OcrLanguageChanged(CultureInfo.GetCultureInfo("fr-FR").NativeName);
        h.Controllers!.ImageText.OnInputLanguageChanged("en-US");
        h.Select();
        Click(h.Actions.AskButton);
        h.Controllers.ImageText.OnInputLanguageChanged("de-DE");
        h.Actions.AskPrompt.Input.Text = "Что это?";
        h.Key(h.Actions.AskPrompt.Input, Key.Enter, Keyboard.KeyDownEvent);
        Assert.DoesNotContain(german, h.ToastTexts());

        h.Escape();
        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.Contains(german, h.ToastTexts());

        h.Controllers.ImageText.OnInputLanguageChanged("fr-FR");
        Assert.Contains(french, h.ToastTexts());
    });

    [Fact]
    public void Ask_without_typing_never_attaches_the_image() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        Click(h.Actions.AskButton);
        h.Select(new Point(20, 200), new Point(45, 225));
        Assert.Equal([typeof(AskDraftStarted), typeof(AskDraftCanceled)],
            h.Commands.Select(command => command.GetType()));
        Click(h.Actions.AskButton);
        h.Actions.AskPrompt.Input.Text = "a";
        h.Window.CloseFromSession();
        Assert.Single(h.Commands.OfType<AskImageAttached>());
        Assert.Equal(2, h.Commands.OfType<AskDraftCanceled>().Count());
    });

    [Fact]
    public void New_selection_resets_ask_prompt() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        Click(h.Actions.AskButton);
        h.Actions.AskPrompt.Input.Text = "draft";
        h.Select(new Point(20, 200), new Point(45, 225));
        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.Empty(h.Actions.AskPrompt.Input.Text);
        Assert.True(h.Actions.Toolbar.IsOpen);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copy_uses_visible_crop_and_closes_only_after_feedback(bool original) => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Translate();
        if (original) Click(h.Actions.TranslateButton);
        Click(h.Actions.CopyButton);
        Assert.NotNull(h.Copied);
        Assert.Equal(h.Request!.Image.PixelWidth, h.Copied!.PixelWidth);
        Assert.Equal(original ? (byte)0 : (byte)255, Pixel(h.Copied, 0, 0)[2]);
        Assert.DoesNotContain(h.Commands, command => command is CancelSession);
        Assert.False(h.Actions.Toolbar.Surface.IsEnabled);
        var toast = Assert.IsType<Grid>(h.Window.VisualState.Bottom.Stack.Children[0]);
        Assert.Equal(TestUiStrings.English.ImageCopied,
            Assert.IsType<TextBlock>(Assert.IsType<Border>(toast.Children[0]).Child).Text);
        // The feedback delay is a DispatcherTimer, so it follows real time.
        DispatcherPump.For(300);
        Assert.DoesNotContain(h.Commands, command => command is CancelSession);
        Assert.True(DispatcherPump.Until(() => h.Commands.OfType<CancelSession>().Any()));
        Assert.Single(h.Commands.OfType<CancelSession>());
    });

    [Fact]
    public void Failed_copy_keeps_toolbar_and_selection_available() => Run(() =>
    {
        using var h = new Harness(copyFails: true);
        h.Select();
        Click(h.Actions.CopyButton);
        Assert.True(h.Actions.Toolbar.Surface.IsEnabled);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Empty(h.Commands);
        Click(h.Actions.SaveButton);
        Assert.IsType<SaveSelectedImage>(Assert.Single(h.Commands));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_captures_visible_pixels_in_a_frozen_image(bool original) => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Translate();
        if (original) Click(h.Actions.TranslateButton);
        Click(h.Actions.SaveButton);
        var saved = Assert.Single(h.Commands.OfType<SaveSelectedImage>());
        Assert.True(saved.Image.IsFrozen);
        Assert.Equal(original ? (byte)0 : (byte)255, Pixel(saved.Image, 0, 0)[2]);
        Click(h.Actions.SaveButton);
        Assert.Single(h.Commands.OfType<SaveSelectedImage>());
    });

    [Theory]
    [InlineData(SearchProviderIds.GoogleLens, false)]
    [InlineData(SearchProviderIds.GoogleLens, true)]
    [InlineData(SearchProviderIds.YandexImages, false)]
    [InlineData(SearchProviderIds.TraceMoe, false)]
    public void Search_uses_selected_provider_and_visible_pixels(string provider, bool original) => Run(() =>
    {
        using var h = new Harness(provider: provider);
        h.Select();
        h.Translate();
        if (original) Click(h.Actions.TranslateButton);
        Click(h.Actions.SearchButton);
        var searched = Assert.Single(h.Commands.OfType<VisualSelection>());
        Assert.Equal(provider, searched.ProviderId);
        var bounds = searched.Selection.Bounds;
        Assert.Equal(original ? 0 : 255, searched.Selection.FrozenFrame.GetPixel(bounds.X, bounds.Y).R);
        Assert.Equal(provider == SearchProviderIds.TraceMoe ? OverlayInteractionMode.WidgetLoading : OverlayInteractionMode.Closing,
            h.Window.Mode);
    });

    [Theory]
    [InlineData(1, false)]
    [InlineData(1.5, true)]
    [InlineData(2, true)]
    public void Translation_changes_only_selected_pixels_and_new_drag_replaces_scope(double scale, bool overscan) => Run(() =>
    {
        using var h = new Harness(scale: scale, overscan: overscan);
        h.Select();
        h.Translate();
        var request = h.Request!;
        Assert.True(request.Image.PixelWidth < 640);
        Assert.True(request.Image.PixelHeight < 400);
        var displayed = (BitmapSource)h.Window.VisualState.Selection.Screenshot.Source;
        var inset = overscan ? 1 : 0;
        var x = (int)Math.Round((50 - inset) * scale);
        var y = (int)Math.Round((50 - inset) * scale);
        Assert.Equal(255, Pixel(displayed, x, y)[2]);
        Assert.Equal(0, Pixel(displayed, x - 1, y)[2]);
        Assert.Equal(0, Pixel(displayed, 639, 399)[2]);
        Assert.Equal(TestUiStrings.English.ShowOriginal, AutomationProperties.GetName(h.Actions.TranslateButton));
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        h.Select(new Point(20, 200), new Point(45, 225));
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
        Assert.Equal(TestUiStrings.English.Translate, AutomationProperties.GetName(h.Actions.TranslateButton));
        Click(h.Actions.TranslateButton);
        var second = h.Commands.OfType<ScreenTranslationRequested>().Last();
        Assert.NotEqual(request.RequestId, second.RequestId);
        Assert.True(second.Image.PixelWidth < request.Image.PixelWidth);
        h.Window.ShowTranslation(new ScreenTranslationResult(request.RequestId, Solid(10, 10, Colors.Blue)));
        Assert.Equal(OverlayInteractionMode.Translating, h.Window.Mode);
    });

    [Fact]
    public void Escape_during_trace_search_after_translation_closes_without_invalid_transition() => Run(() =>
    {
        using var h = new Harness(provider: SearchProviderIds.TraceMoe);
        h.Select();
        h.Translate();
        Click(h.Actions.SearchButton);
        Assert.Equal(OverlayInteractionMode.WidgetLoading, h.Window.Mode);

        h.Escape();

        Assert.Equal(OverlayInteractionMode.Closing, h.Window.Mode);
        Assert.Single(h.Commands.OfType<CancelSession>());
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closing_trace_result_restores_fullscreen_translation_and_keeps_visible_pixels(bool translated) => Run(() =>
    {
        using var h = new Harness(provider: SearchProviderIds.TraceMoe);
        h.Select();
        if (translated) h.Translate();
        var visible = (BitmapSource)h.Window.VisualState.Selection.Screenshot.Source;
        Click(h.Actions.SearchButton);
        Assert.Same(visible, h.Window.VisualState.Selection.Screenshot.Source);
        h.Window.ShowWidgetResult(VisualSearchPreparationOutcome.Ready(PreparedVisualSearch.ForTraceMoe(null)));
        var close = Descendants(h.Window.VisualState.Bottom.Stack).OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == TestUiStrings.English.Close);
        // The result becomes interactive after thread-pool continuations, not after a fixed delay.
        Assert.True(DispatcherPump.Until(() => Ancestors(close, h.Window.VisualState.Bottom.Stack).All(x => x.IsHitTestVisible)));
        Click(close);
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
        Assert.False(h.Actions.Toolbar.IsOpen);

        var previousRequests = h.Commands.OfType<ScreenTranslationRequested>().Count();
        Click(h.Window.VisualState.TranslationAction.Button);

        Assert.Equal(previousRequests + 1, h.Commands.OfType<ScreenTranslationRequested>().Count());
        var request = h.Commands.OfType<ScreenTranslationRequested>().Last();
        Assert.Equal(640, request.Image.PixelWidth);
        Assert.Equal(400, request.Image.PixelHeight);
        Assert.Same(visible, request.Image);
        Assert.Equal(translated ? (byte)255 : (byte)0, Pixel(request.Image, 60, 60)[2]);
        Assert.Equal(0, Pixel(request.Image, 0, 0)[2]);
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static IEnumerable<UIElement> Ancestors(DependencyObject element, UIElement root)
    {
        for (var current = VisualTreeHelper.GetParent(element); current is not null && current != root; current = VisualTreeHelper.GetParent(current))
            if (current is UIElement ancestor) yield return ancestor;
    }

    [Fact]
    public void Regional_translation_preserves_consent_and_recovers_from_failure() => Run(() =>
    {
        using var h = new Harness(consent: false);
        h.Select();
        Click(h.Actions.TranslateButton);
        Assert.Equal(OverlayInteractionMode.TranslationConsent, h.Window.Mode);
        Assert.Empty(h.Commands);
        h.Escape();
        Assert.True(h.Actions.Toolbar.IsOpen);
        h.Consent = true;
        Click(h.Actions.TranslateButton);
        var request = Assert.Single(h.Commands.OfType<ScreenTranslationRequested>());
        h.Window.ShowTranslationFailure(request.RequestId, TranslationFailure.Network);
        Assert.Equal(OverlayInteractionMode.TranslationResult, h.Window.Mode);
        h.Escape();
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Click(h.Actions.TranslateButton);
        Assert.Equal(2, h.Commands.OfType<ScreenTranslationRequested>().Count());
    });

    [Fact]
    public void Clicking_background_while_translating_does_not_reset_region() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        Click(h.Actions.TranslateButton);
        var request = Assert.Single(h.Commands.OfType<ScreenTranslationRequested>());
        var input = h.Window.VisualState.Selection.InputSurface;
        input.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent, Source = input });
        h.Window.ShowTranslation(new ScreenTranslationResult(request.RequestId, Solid(20, 20, Colors.Red)));
        var displayed = (BitmapSource)h.Window.VisualState.Selection.Screenshot.Source;
        Assert.Equal(0, Pixel(displayed, 0, 0)[2]);
        Assert.Equal(255, Pixel(displayed, 60, 60)[2]);
        Assert.True(h.Actions.Toolbar.IsOpen);
    });

    [Fact]
    public void Ctrl_drag_draws_around_an_open_selection_without_searching() => Run(() =>
    {
        using var h = new Harness();
        h.Select();

        h.Draw(new Point(60, 70), new Point(100, 70), new Point(140, 70));

        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Equal(1, h.Controllers!.Pen!.StrokeCount);
        Assert.Equal(2, h.Window.VisualState.Selection.Ink.Children.Count);
        Assert.Empty(h.Commands);
    });

    [Fact]
    public void Copy_includes_the_ink_with_its_white_outline() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Draw(new Point(60, 70), new Point(140, 70));
        var bounds = h.Controllers!.ImageSelection.Bounds!.Value;

        Click(h.Actions.CopyButton);

        Assert.NotNull(h.Copied);
        Assert.Equal(bounds.Width, h.Copied!.PixelWidth);
        AssertInk(Pixel(h.Copied, 100 - bounds.X, 70 - bounds.Y));
        AssertOutline(Pixel(h.Copied, 100 - bounds.X, 72 - bounds.Y));
        AssertBlack(Pixel(h.Copied, 100 - bounds.X, 76 - bounds.Y));
    });

    [Fact]
    public void Ink_lands_on_screen_pixels_under_scaling_and_overscan() => Run(() =>
    {
        using var h = new Harness(scale: 1.5, overscan: true);
        h.Select(new Point(40, 40), new Point(160, 120));
        h.Draw(new Point(60, 70), new Point(140, 70));
        var bounds = h.Controllers!.ImageSelection.Bounds!.Value;

        Click(h.Actions.CopyButton);

        // Dip 70 maps to pixel (70 - 1) * 1.5 = 103.5, and the 4-dip ink spans 6 pixels around it.
        AssertInk(Pixel(h.Copied!, 148 - bounds.X, 103 - bounds.Y));
        AssertOutline(Pixel(h.Copied!, 148 - bounds.X, 107 - bounds.Y));
        AssertBlack(Pixel(h.Copied!, 148 - bounds.X, 112 - bounds.Y));
    });

    [Fact]
    public void Ask_attaches_the_ink() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Draw(new Point(60, 70), new Point(140, 70));
        var bounds = h.Controllers!.ImageSelection.Bounds!.Value;

        h.Type("w");

        var attached = Assert.Single(h.Commands.OfType<AskImageAttached>());
        var pixel = attached.Selection.FrozenFrame.GetPixel(100 - bounds.X, 70 - bounds.Y);
        AssertInk([pixel.B, pixel.G, pixel.R, pixel.A]);
    });

    [Fact]
    public void Search_reads_the_screen_without_ink() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Draw(new Point(60, 70), new Point(140, 70));

        Click(h.Actions.SearchButton);

        var search = Assert.Single(h.Commands.OfType<VisualSelection>());
        var pixel = search.Selection.FrozenFrame.GetPixel(100, 70);
        AssertBlack([pixel.B, pixel.G, pixel.R, pixel.A]);
    });

    [Fact]
    public void Ctrl_z_removes_the_last_stroke() => Run(() =>
    {
        using var h = new Harness();
        h.Draw(new Point(60, 70), new Point(140, 70));
        h.Draw(new Point(60, 90), new Point(140, 90));

        Assert.True(h.Window.TryHandleShortcut(Key.Z, ModifierKeys.Control));

        Assert.Equal(1, h.Controllers!.Pen!.StrokeCount);
        Assert.Equal(2, h.Window.VisualState.Selection.Ink.Children.Count);
        Assert.True(h.Window.TryHandleShortcut(Key.Z, ModifierKeys.Control));
        Assert.False(h.Window.TryHandleShortcut(Key.Z, ModifierKeys.Control));
        Assert.Empty(h.Window.VisualState.Selection.Ink.Children);
        // Both undos share one toast rather than stacking.
        Assert.Equal([TestUiStrings.English.InkUndone], h.ToastTexts());
    });

    [Fact]
    public void An_undone_stroke_fades_out_but_leaves_the_picture_at_once() => Run(() =>
    {
        using var time = ManualAnimationClock.Install();
        using var h = new Harness(animations: true);
        h.Select();
        h.Draw(new Point(60, 70), new Point(140, 70));
        var bounds = h.Controllers!.ImageSelection.Bounds!.Value;
        var strokes = h.Window.VisualState.Selection.Ink.Children.Cast<UIElement>().ToArray();

        Assert.True(h.Window.TryHandleShortcut(Key.Z, ModifierKeys.Control));

        Assert.False(h.Controllers.Pen!.HasInk);
        AssertBlack(Pixel(h.Controllers.Pen!.Crop(bounds), 100 - bounds.X, 70 - bounds.Y));
        time.Advance(90);
        Assert.All(strokes, stroke => Assert.InRange(stroke.Opacity, 0.01, 0.99));
        time.Advance(200);
        Assert.Empty(h.Window.VisualState.Selection.Ink.Children);
    });

    [Fact]
    public void Pen_cursor_shows_only_while_ctrl_is_held() => Run(() =>
    {
        using var h = new Harness();

        h.Move(new Point(300, 200), ModifierKeys.Control);
        Assert.Same(Cursors.Pen, h.Window.Cursor);

        h.Move(new Point(310, 200), ModifierKeys.None);
        Assert.Same(Cursors.Cross, h.Window.Cursor);

        // Leaving onto the toolbars produces no further move over the screen, so the pen must go on leave.
        h.Move(new Point(300, 200), ModifierKeys.Control);
        var input = h.Window.VisualState.Selection.InputSurface;
        input.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent, Source = input });
        Assert.Same(Cursors.Cross, h.Window.Cursor);
    });

    [Fact]
    public void An_open_question_keeps_its_image_so_the_pen_is_off() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Type("w");

        h.Move(new Point(300, 200), ModifierKeys.Control);

        Assert.False(h.Controllers!.Pen!.CanDraw);
        Assert.False(h.Controllers.Pen!.Begin(new Point(60, 70)));
        Assert.NotSame(Cursors.Pen, h.Window.Cursor);
        Assert.True(h.Actions.Toolbar.IsPromptOpen);
    });

    [Theory]
    [InlineData(1, false)]
    [InlineData(1.5, true)]
    public void Ctrl_a_selects_the_whole_screen_and_copies_it(double scale, bool overscan) => Run(() =>
    {
        using var h = new Harness(scale: scale, overscan: overscan);
        h.Sounds.Clear();

        Assert.True(h.Window.TryHandleShortcut(Key.A, ModifierKeys.Control));

        Assert.Equal(new GdiRectangle(0, 0, 640, 400), h.Controllers!.ImageSelection.Bounds);
        Assert.Equal([CircleToSearch.Sounds.UiSound.SelectionDone], h.Sounds);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Assert.Empty(h.Commands);
        Assert.True(h.Window.TryHandleShortcut(Key.C, ModifierKeys.Control));
        Assert.Equal((640, 400), (h.Copied!.PixelWidth, h.Copied.PixelHeight));
    });

    [Fact]
    public void Ctrl_a_replaces_an_open_selection_and_escape_goes_back_to_selecting() => Run(() =>
    {
        using var h = new Harness();
        h.Select();

        Assert.True(h.Window.TryHandleShortcut(Key.A, ModifierKeys.Control));
        Assert.Equal(new GdiRectangle(0, 0, 640, 400), h.Controllers!.ImageSelection.Bounds);

        h.Escape();
        Assert.Null(h.Controllers.ImageSelection.Bounds);
        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
    });

    [Fact]
    public void Ctrl_a_keeps_an_open_question_and_its_selection() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Type("w");
        var bounds = h.Controllers!.ImageSelection.Bounds;

        Assert.False(h.Window.TryHandleShortcut(Key.A, ModifierKeys.Control));

        Assert.Equal(bounds, h.Controllers.ImageSelection.Bounds);
        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.Equal("w", h.Actions.AskPrompt.Input.Text);
    });

    [Fact]
    public void Typing_a_letter_over_the_bare_screen_asks_without_the_screen() => Run(() =>
    {
        using var h = new Harness();
        h.Type("5");
        Assert.False(h.Actions.Toolbar.IsOpen);

        h.Type("w");

        var prompt = h.Actions.AskPrompt;
        Assert.Null(h.Controllers!.ImageSelection.Bounds);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.Equal("w", prompt.Input.Text);
        Assert.True(prompt.Attachment!.IsShown);
        Assert.False(prompt.Attachment.IsAttached);
        Assert.Equal(TestUiStrings.English.AskAddScreen, prompt.Attachment.Label);
        Assert.Equal(TestUiStrings.English.AskPlaceholderTextOnly, prompt.Hint.Text);
        Assert.True(h.Window.VisualState.Selection.SelectionFrame.Data?.IsEmpty() ?? true);
        Assert.False(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
        Assert.Equal([typeof(AskDraftStarted)], h.Commands.Select(command => command.GetType()));

        h.Key(prompt.Input, Key.Enter, Keyboard.KeyDownEvent);

        var asked = h.Commands.OfType<AskAboutSelection>().Single();
        Assert.False(asked.IncludesImage);
        Assert.Equal("w", asked.Question);
    });

    [Fact]
    public void Typing_over_the_bare_screen_does_nothing_while_ask_is_hidden() => Run(() =>
    {
        using var h = new Harness(hiddenActions: SelectionToolbarAction.Ask);

        h.Type("w");

        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.True(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
        Assert.Empty(h.Commands);
    });

    [Fact]
    public void Text_that_cannot_be_typed_leaves_the_bare_screen_untouched() => Run(() =>
    {
        using var h = new Harness();

        h.Type("w\u0001");

        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.False(h.Controllers!.ImageSelection.IsBareQuestion);
        Assert.True(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
        Assert.Empty(h.Commands);
    });

    [Fact]
    public void Questions_about_a_lasso_or_ctrl_a_have_no_screen_chip() => Run(() =>
    {
        using var h = new Harness();
        h.Select();
        h.Type("w");
        Assert.False(h.Actions.AskPrompt.Attachment!.IsShown);
        h.Escape();
        h.Escape();

        Assert.True(h.Window.TryHandleShortcut(Key.A, ModifierKeys.Control));
        h.Type("w");

        Assert.False(h.Actions.AskPrompt.Attachment.IsShown);
        Assert.Equal(TestUiStrings.English.AskPlaceholder, h.Actions.AskPrompt.Hint.Text);
        h.Escape();
        Assert.NotNull(h.Controllers!.ImageSelection.Bounds);
        Assert.True(h.Actions.Toolbar.IsOpen);
    });

    [Fact]
    public void Plus_adds_the_whole_screen_and_sends_it_only_with_the_question() => Run(() =>
    {
        using var h = new Harness();
        h.Type("w");
        var prompt = h.Actions.AskPrompt;

        Click(prompt.Attachment!.Root);
        prompt.Input.AppendText("x");

        var screen = new GdiRectangle(0, 0, 640, 400);
        Assert.Equal(screen, h.Controllers!.ImageSelection.Bounds);
        Assert.True(prompt.Attachment.IsAttached);
        Assert.Equal(TestUiStrings.English.AskWholeScreen, prompt.Attachment.Label);
        Assert.Equal(TestUiStrings.English.AskPlaceholder, prompt.Hint.Text);
        Assert.False(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Assert.True(prompt.Input.IsKeyboardFocused);
        Assert.Empty(h.Commands.OfType<AskImageAttached>());

        h.Key(prompt.Input, Key.Enter, Keyboard.KeyDownEvent);

        var asked = h.Commands.OfType<AskAboutSelection>().Single();
        Assert.True(asked.IncludesImage);
        Assert.Equal(screen, asked.Selection!.Bounds);
        Assert.Equal("wx", asked.Question);
    });

    [Fact]
    public void Removing_the_added_screen_sends_the_question_alone() => Run(() =>
    {
        using var h = new Harness();
        h.Type("w");
        var prompt = h.Actions.AskPrompt;
        Click(prompt.Attachment!.Root);

        Click(prompt.Attachment.Root);

        Assert.Null(h.Controllers!.ImageSelection.Bounds);
        Assert.False(prompt.Attachment.IsAttached);
        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.True(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Assert.Equal(TestUiStrings.English.AskPlaceholderTextOnly, prompt.Hint.Text);
        prompt.Input.Text = "what is a quark";
        h.Key(prompt.Input, Key.Enter, Keyboard.KeyDownEvent);

        Assert.Equal([typeof(AskDraftStarted), typeof(AskAboutSelection)], h.Commands.Select(command => command.GetType()));
        var asked = h.Commands.OfType<AskAboutSelection>().Single();
        Assert.False(asked.IncludesImage);
        Assert.Equal("what is a quark", asked.Question);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Escape_from_a_bare_question_returns_to_the_bare_screen(bool screenAdded) => Run(() =>
    {
        using var h = new Harness();
        h.Type("w");
        if (screenAdded) Click(h.Actions.AskPrompt.Attachment!.Root);

        h.Escape();

        Assert.Null(h.Controllers!.ImageSelection.Bounds);
        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.False(h.Controllers.ImageSelection.IsBareQuestion);
        Assert.True(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Assert.True(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
        Assert.Single(h.Commands.OfType<AskDraftCanceled>());
        Assert.Empty(h.Commands.OfType<CancelSession>());
        h.Type("w");
        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.False(h.Actions.AskPrompt.Attachment!.IsAttached);
    });

    [Fact]
    public void A_right_click_keeps_a_bare_question_open() => Run(() =>
    {
        using var h = new Harness();
        h.Type("w");

        h.RightClick(EmptyPoint);

        Assert.True(h.Actions.Toolbar.IsPromptOpen);
        Assert.False(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
        Assert.Equal(TestUiStrings.English.SelectionTooSmall, h.ToastText());
    });

    [Fact]
    public void A_lasso_drawn_during_a_bare_question_replaces_it() => Run(() =>
    {
        using var h = new Harness();
        h.Type("w");

        h.Select();

        Assert.NotNull(h.Controllers!.ImageSelection.Bounds);
        Assert.False(h.Controllers.ImageSelection.IsBareQuestion);
        Assert.False(h.Actions.Toolbar.IsPromptOpen);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Single(h.Commands.OfType<AskDraftCanceled>());
    });

    [Fact]
    public void Turned_off_pen_leaves_ctrl_with_its_old_meaning() => Run(() =>
    {
        using var h = new Harness(pen: false);
        h.Select();

        h.Move(new Point(300, 200), ModifierKeys.Control);

        Assert.Null(h.Controllers!.Pen);
        Assert.NotSame(Cursors.Pen, h.Window.Cursor);
        Assert.False(h.Window.TryHandleShortcut(Key.Z, ModifierKeys.Control));
        Assert.Empty(h.Window.VisualState.Selection.Ink.Children);
        Click(h.Actions.CopyButton);
        Assert.NotNull(h.Copied);
    });

    [Fact]
    public void Text_selection_inside_rmb_selection_keeps_frame_and_isolates_text_from_outside_words() => Run(() =>
    {
        var inside1 = new OcrWord(0, 0, 0, "inside1", new GdiRectangle(60, 60, 45, 16));
        var outside1 = new OcrWord(1, 0, 1, "outside1", new GdiRectangle(220, 60, 55, 16));
        var inside2 = new OcrWord(2, 1, 2, "inside2", new GdiRectangle(60, 90, 45, 16));
        var outside2 = new OcrWord(3, 1, 3, "outside2", new GdiRectangle(220, 90, 55, 16));
        var document = new OcrDocument("en", new GdiSize(640, 400),
        [
            new OcrLine(0, 0, GdiRectangle.Union(inside1.BoundsPx, outside1.BoundsPx), [inside1, outside1]),
            new OcrLine(1, 1, GdiRectangle.Union(inside2.BoundsPx, outside2.BoundsPx), [inside2, outside2]),
        ]);
        using var h = new Harness(ocr: new ImmediateRecognizer(document));
        WpfUi.PumpUntil(() => h.HoverShowsText(new Point(70, 68)), "OCR delivery timed out.");
        h.Select(new Point(50, 50), new Point(150, 120));

        Assert.False(h.HoverShowsText(new Point(230, 68)));
        Assert.True(h.HoverShowsText(new Point(70, 68)));

        h.LeftDragWithPreview(new Point(70, 68), new Point(70, 98));

        Assert.Equal(new GdiRectangle(50, 50, 100, 70), h.Controllers!.ImageSelection.Bounds);
        Assert.False(h.Window.VisualState.Selection.SelectionFrame.Data.IsEmpty());
        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);

        Assert.True(h.Window.TryHandleShortcut(Key.C, ModifierKeys.Control));
        Assert.Equal($"inside1{Environment.NewLine}inside2", h.CopiedText);
        Assert.Null(h.Copied);

        Assert.True(h.Window.TryHandleShortcut(Key.Enter, ModifierKeys.None));
        Assert.Equal($"inside1{Environment.NewLine}inside2",
            Assert.Single(h.Commands.OfType<SearchSelectedText>()).Text);
        Assert.Empty(h.Commands.OfType<VisualSelection>());
    });

    [Fact]
    public void Escape_and_clicking_inside_rmb_selection_clear_text_selection_and_restore_image_toolbar() => Run(() =>
    {
        var inside = new OcrWord(0, 0, 0, "inside", new GdiRectangle(60, 110, 45, 16));
        var document = new OcrDocument("en", new GdiSize(640, 400),
            [new OcrLine(0, 0, inside.BoundsPx, [inside])]);
        using var h = new Harness(ocr: new ImmediateRecognizer(document));
        WpfUi.PumpUntil(() => h.HoverShowsText(new Point(70, 118)), "OCR delivery timed out.");
        h.Select(new Point(50, 100), new Point(250, 220));

        h.LeftDragWithPreview(new Point(70, 118), new Point(90, 118));
        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.False(h.Actions.Toolbar.IsOpen);

        h.Escape();
        Assert.False(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.NotNull(h.Controllers!.ImageSelection.Bounds);

        h.LeftDragWithPreview(new Point(70, 118), new Point(90, 118));
        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);

        h.LeftClickWithPreview(new Point(220, 200));
        Assert.False(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.NotNull(h.Controllers.ImageSelection.Bounds);
        Assert.DoesNotContain(TestUiStrings.English.SelectionTooSmall, h.ToastTexts());

        h.LeftDragWithPreview(new Point(70, 118), new Point(90, 118));
        h.LeftClickWithPreview(EmptyPoint);
        Assert.False(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.False(h.Actions.Toolbar.IsOpen);
        Assert.Null(h.Controllers.ImageSelection.Bounds);
        Assert.True(h.Window.VisualState.Actions.Tray.IsHitTestVisible);
    });

    [Fact]
    public void Selecting_translated_text_inside_rmb_selection_keeps_translation_and_frame() => Run(() =>
    {
        var inside = new OcrWord(0, 0, 0, "translated", new GdiRectangle(60, 60, 60, 16));
        var outside = new OcrWord(1, 0, 1, "outside", new GdiRectangle(220, 60, 50, 16));
        var document = new OcrDocument("en", new GdiSize(640, 400),
            [new OcrLine(0, 0, GdiRectangle.Union(inside.BoundsPx, outside.BoundsPx), [inside, outside])]);
        using var h = new Harness(ocr: new ImmediateRecognizer(document));
        h.Select(new Point(50, 50), new Point(150, 120));
        h.Translate();
        WpfUi.PumpUntil(() => h.HoverShowsText(new Point(70, 68)), "Translated OCR delivery timed out.");

        Assert.False(h.HoverShowsText(new Point(230, 68)));
        h.LeftDragWithPreview(new Point(70, 68), new Point(100, 68));

        Assert.Equal(OverlayInteractionMode.TranslationShown, h.Window.Mode);
        Assert.NotNull(h.Controllers!.ImageSelection.Bounds);
        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.False(h.Actions.Toolbar.IsOpen);

        h.Escape();
        Assert.Equal(OverlayInteractionMode.TranslationShown, h.Window.Mode);
        Assert.False(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Equal(TestUiStrings.English.ShowOriginal, AutomationProperties.GetName(h.Actions.TranslateButton));

        h.Escape();
        Assert.Equal(OverlayInteractionMode.Selecting, h.Window.Mode);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.Equal(TestUiStrings.English.Translate, AutomationProperties.GetName(h.Actions.TranslateButton));

        h.Escape();
        Assert.Null(h.Controllers.ImageSelection.Bounds);
        Assert.False(h.Actions.Toolbar.IsOpen);
    });

    [Fact]
    public void Ask_prompt_suppresses_text_hover_and_alt_drag_still_starts_visual_search() => Run(() =>
    {
        var inside = new OcrWord(0, 0, 0, "inside", new GdiRectangle(60, 60, 45, 16));
        var document = new OcrDocument("en", new GdiSize(640, 400),
            [new OcrLine(0, 0, inside.BoundsPx, [inside])]);
        using var h = new Harness(ocr: new ImmediateRecognizer(document));
        WpfUi.PumpUntil(() => h.HoverShowsText(new Point(70, 68)), "OCR delivery timed out.");
        h.Select(new Point(50, 50), new Point(150, 120));

        Assert.True(h.HoverShowsText(new Point(70, 68)));
        Click(h.Actions.AskButton);
        Assert.False(h.HoverShowsText(new Point(70, 68)));

        h.Escape();
        Assert.True(h.HoverShowsText(new Point(70, 68)));

        h.LeftDragWithPreview(new Point(70, 68), new Point(140, 110), ModifierKeys.Alt);
        Assert.Null(h.Controllers!.ImageSelection.Bounds);
        Assert.Single(h.Commands.OfType<VisualSelection>());
    });

    [Fact]
    public void Clicking_overlay_chrome_over_text_dismisses_text_selection_and_pen_replaces_it_in_rmb_frame() => Run(() =>
    {
        var inside = new OcrWord(0, 0, 0, "inside", new GdiRectangle(60, 60, 45, 16));
        var document = new OcrDocument("en", new GdiSize(640, 400),
            [new OcrLine(0, 0, inside.BoundsPx, [inside])]);
        using var h = new Harness(ocr: new ImmediateRecognizer(document));
        WpfUi.PumpUntil(() => h.HoverShowsText(new Point(70, 68)), "OCR delivery timed out.");

        // Select text on bare screen, then click a bottom chrome button whose pointer coordinate overlaps the word.
        h.LeftDragWithPreview(new Point(70, 68), new Point(90, 68));
        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        h.Window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent,
            Source = h.Window.VisualState.Music.Button,
        });
        Assert.False(h.Window.VisualState.TextSelection.Toolbar.IsOpen);

        // Inside an RMB selection, Ctrl+drag dismisses the text selection and draws ink while keeping the RMB frame.
        h.Select(new Point(50, 50), new Point(150, 120));
        h.LeftDragWithPreview(new Point(70, 68), new Point(90, 68));
        Assert.True(h.Window.VisualState.TextSelection.Toolbar.IsOpen);

        h.Draw(new Point(70, 68), new Point(120, 68));
        Assert.False(h.Window.VisualState.TextSelection.Toolbar.IsOpen);
        Assert.True(h.Actions.Toolbar.IsOpen);
        Assert.NotNull(h.Controllers!.ImageSelection.Bounds);
        Assert.Equal(1, h.Controllers.Pen!.StrokeCount);
    });

    private static void AssertInk(byte[] bgra) => Assert.True(bgra[2] > 200 && bgra[1] < 80 && bgra[0] < 80,
        $"Expected ink, got B{bgra[0]} G{bgra[1]} R{bgra[2]}.");

    private static void AssertOutline(byte[] bgra) => Assert.True(bgra.Take(3).All(channel => channel > 200),
        $"Expected the white outline, got B{bgra[0]} G{bgra[1]} R{bgra[2]}.");

    private static void AssertBlack(byte[] bgra) => Assert.True(bgra.Take(3).All(channel => channel < 20),
        $"Expected the untouched screen, got B{bgra[0]} G{bgra[1]} R{bgra[2]}.");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Encoders_write_requested_format_at_original_resolution(bool png)
    {
        var source = Solid(200, 100, Colors.Red);
        using var stream = new MemoryStream();
        ImageSaveService.Encode(source, stream, png);
        stream.Position = 0;
        var decoded = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.Equal(png, decoded is PngBitmapDecoder);
        Assert.Equal(!png, decoded is JpegBitmapDecoder);
        Assert.Equal(200, decoded.Frames[0].PixelWidth);
        Assert.Equal(100, decoded.Frames[0].PixelHeight);
    }

    private static byte[] Pixel(BitmapSource image, int x, int y)
    {
        var formatted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        formatted.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel;
    }

    private static BitmapSource Solid(int width, int height, Color color)
    {
        var pixels = Enumerable.Range(0, width * height).SelectMany(_ => new[] { color.B, color.G, color.R, color.A }).ToArray();
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        source.Freeze();
        return source;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Run(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { error = exception; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(error);
    }

    private sealed class ImmediateRecognizer(OcrDocument document) : IOcrRecognizer
    {
        public Task<OcrRecognitionOutcome> RecognizeAsync(
            BitmapSource source, string? requestedLanguageTag, CancellationToken cancellationToken) =>
            Task.FromResult(OcrRecognitionOutcome.Success(document));
    }

    private sealed class Harness : IDisposable
    {
        private readonly GdiBitmap _frame = new(640, 400);
        private Point _point;
        internal bool Consent;
        internal List<IOverlayCommand> Commands { get; } = [];
        internal OverlayWindow Window { get; }
        internal OverlayControllers? Controllers { get; private set; }
        internal ImageSelectionVisual Actions => Window.VisualState.ImageSelection;

        internal IEnumerable<string> ToastTexts() => Window.VisualState.Bottom.Stack.Children.OfType<Grid>()
            .Select(toast => toast.Children.OfType<Border>().FirstOrDefault()?.Child)
            .OfType<TextBlock>().Select(text => text.Text);
        internal BitmapSource? Copied;
        internal string? CopiedText;
        internal ScreenTranslationRequested? Request;
        internal ModifierKeys Modifiers;
        internal List<CircleToSearch.Sounds.UiSound> Sounds { get; } = [];

        internal Harness(string provider = SearchProviderIds.GoogleLens, bool copyFails = false,
            double scale = 1, bool overscan = false, bool consent = true,
            SelectionToolbarAction hiddenActions = SelectionToolbarAction.None, IOcrRecognizer? ocr = null,
            KeyboardLanguageSnapshot inputLanguage = default, bool animations = false, bool pen = true,
            string translationTarget = "en", OcrLanguageCatalog? ocrLanguages = null)
        {
            Consent = consent;
            using (var graphics = System.Drawing.Graphics.FromImage(_frame)) graphics.Clear(System.Drawing.Color.Black);
            var monitor = new GdiRectangle(0, 0, 640, 400);
            var factory = TestOverlayControllers.CreateFactory(
                setClipboard: text => CopiedText = text,
                animationsEnabled: () => animations, pointerPosition: _ => _point,
                translationConsentAccepted: () => Consent, ocrRecognizer: ocr, modifiers: () => Modifiers, playSound: Sounds.Add,
                ocrLanguages: ocrLanguages,
                setImageClipboard: image =>
                {
                    if (copyFails) throw new InvalidOperationException("clipboard busy");
                    Copied = image;
                });
            Window = new OverlayWindow(_frame, monitor, monitor, scale,
                new OverlayLaunchOptions(new OverlayOptions(0, 12), TestUiStrings.English,
                    [new(provider, provider)], provider, new SearchSessionOptions(TranslationTargetLanguageTag: translationTarget, InputLanguage: inputLanguage,
                        HiddenToolbarActions: hiddenActions, Pen: pen)),
                Commands.Add,
                new OverlayControllerFactory(context => Controllers = factory.Create(context)), overscan: overscan);
            Window.Show();
            Window.UpdateLayout();
        }

        internal void Select(Point? start = null, Point? end = null)
        {
            _point = start ?? new Point(50, 50);
            Raise(UIElement.MouseRightButtonDownEvent);
            _point = end ?? new Point(150, 120);
            var input = Window.VisualState.Selection.InputSurface;
            input.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent, Source = input });
            Raise(UIElement.MouseRightButtonUpEvent);
            Window.UpdateLayout();
        }

        internal void RightClick(Point? point = null)
        {
            RightDown(point ?? EmptyPoint);
            Raise(UIElement.MouseRightButtonUpEvent);
        }

        internal void RightDown(Point point)
        {
            _point = point;
            Raise(UIElement.MouseRightButtonDownEvent);
        }

        internal void LeftDrag(Point start, Point end)
        {
            var input = Window.VisualState.Selection.InputSurface;
            _point = start;
            Raise(UIElement.MouseLeftButtonDownEvent, MouseButton.Left);
            _point = end;
            input.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent, Source = input });
            Raise(UIElement.MouseLeftButtonUpEvent, MouseButton.Left);
        }

        internal void LeftDragWithPreview(Point start, Point end, ModifierKeys modifiers = ModifierKeys.None)
        {
            var input = Window.VisualState.Selection.InputSurface;
            Modifiers = modifiers;
            _point = start;
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent, Source = input };
            Window.RaiseEvent(press);
            if (!press.Handled) Raise(UIElement.MouseLeftButtonDownEvent, MouseButton.Left);
            _point = end;
            input.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent, Source = input });
            Raise(UIElement.MouseLeftButtonUpEvent, MouseButton.Left);
            Modifiers = ModifierKeys.None;
            Window.UpdateLayout();
        }

        internal void LeftClickWithPreview(Point point, ModifierKeys modifiers = ModifierKeys.None) =>
            LeftDragWithPreview(point, point, modifiers);

        internal void Draw(params Point[] points)
        {
            var input = Window.VisualState.Selection.InputSurface;
            Modifiers = ModifierKeys.Control;
            _point = points[0];
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent, Source = input };
            input.RaiseEvent(press);
            if (!press.Handled) Raise(UIElement.MouseLeftButtonDownEvent, MouseButton.Left);
            foreach (var point in points.Skip(1)) Move(point, ModifierKeys.Control);
            Raise(UIElement.MouseLeftButtonUpEvent, MouseButton.Left);
            Modifiers = ModifierKeys.None;
        }

        internal void Move(Point point, ModifierKeys modifiers)
        {
            var input = Window.VisualState.Selection.InputSurface;
            Modifiers = modifiers;
            _point = point;
            input.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent, Source = input });
        }

        // Hovering has no side effects, so it can be retried until the OCR document arrives.
        internal bool HoverShowsText(Point point)
        {
            var input = Window.VisualState.Selection.InputSurface;
            _point = point;
            input.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent, Source = input });
            return Window.Cursor == Cursors.IBeam;
        }

        internal Point ToolbarCenter()
        {
            var surface = Actions.Toolbar.Surface;
            return new Point(
                Canvas.GetLeft(surface) + surface.ActualWidth / 2,
                Canvas.GetTop(surface) + surface.ActualHeight / 2);
        }

        internal string ToastText()
        {
            var toastSlot = Assert.IsType<Grid>(Window.VisualState.Bottom.Stack.Children[0]);
            return Assert.IsType<TextBlock>(Assert.IsType<Border>(Assert.Single(toastSlot.Children)).Child).Text;
        }

        internal void Translate()
        {
            Click(Actions.TranslateButton);
            Request = Commands.OfType<ScreenTranslationRequested>().Last();
            Window.ShowTranslation(new ScreenTranslationResult(Request.RequestId, Solid(30, 20, Colors.Red)));
            Window.UpdateLayout();
        }

        internal void Escape() => Key(Window, System.Windows.Input.Key.Escape, Keyboard.PreviewKeyDownEvent);

        internal void Type(string text) =>
            Window.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,
                new TextComposition(InputManager.Current, Window, text))
            { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });

        internal void Key(UIElement target, Key key, RoutedEvent routedEvent) =>
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(Window)!, 0, key)
            { RoutedEvent = routedEvent });

        private void Raise(RoutedEvent routedEvent, MouseButton button = MouseButton.Right)
        {
            var input = Window.VisualState.Selection.InputSurface;
            input.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button)
            { RoutedEvent = routedEvent, Source = input });
        }

        public void Dispose()
        {
            Window.CloseFromSession();
            foreach (var command in Commands) OverlayCommandOwnership.DisposePayload(command);
            _frame.Dispose();
        }
    }
}
