using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CircleToSearch.Capture.OverlayInteractions;

internal sealed class OverlayInputRouter(
    OverlayControllers controllers,
    OverlayVisual visual,
    OverlayModeCoordinator modes,
    FrameworkElement focusRoot,
    Action<Cursor> setCursor,
    Action selectionStarted,
    Action restoreSelectionChrome,
    Action cancel,
    bool debugEnabled)
{
    private bool _focusMovedByKeyboard;

    internal void OnPreviewMouseDown() => _focusMovedByKeyboard = false;

    internal void HandlePreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down) _focusMovedByKeyboard = true;
        if (debugEnabled &&
            e.Key == Key.D &&
            Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            modes.SetDebugPanelOpen(!controllers.Debug.IsOpen);
            e.Handled = true;
            return;
        }
        if (CanUseShortcuts() && !e.IsRepeat && TryHandleShortcut(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Escape) return;
        if (!TryStepBack()) cancel();
        e.Handled = true;
    }

    internal void HandlePreviewTextInput(TextCompositionEventArgs e)
    {
        if (CanUseShortcuts() && (controllers.ImageSelection.TryTypeQuestion(e.Text) || TryStartBareQuestion(e.Text)))
            e.Handled = true;
    }

    // Mouse Back mirrors Escape but never closes the overlay: side buttons are easy to press by accident.
    // Where Escape would close it from a result card, Back returns to selecting instead.
    internal void HandlePreviewMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.XButton1) return;
        e.Handled = true;
        if (modes.IsFinished ||
            e.LeftButton == MouseButtonState.Pressed ||
            e.RightButton == MouseButtonState.Pressed ||
            TryStepBack()) return;
        if (!controllers.Music.TryCloseResult()) controllers.Widget.TryCloseResult();
    }

    internal void HandlePreviewMouseLeftButtonDown(MouseButtonEventArgs e, bool isChrome)
    {
        // Drawing and text selection inside an open RMB selection keep that frame alive instead of dismissing it.
        // While a question is open its image is already taken, so a Ctrl press then neither draws nor dismisses.
        if ((controllers.ImageSelection.Bounds is not null || controllers.ImageSelection.IsBareQuestion) && !isChrome)
        {
            if (controllers.Pointer.PenHeld)
            {
                if (controllers.Pen?.CanDraw != true)
                {
                    e.Handled = true;
                    return;
                }
            }
            else if (!modes.CanAcceptPointerInput())
            {
                e.Handled = true;
                return;
            }
            else if (controllers.ImageSelection.Bounds is not null && !controllers.ImageSelection.IsPromptOpen &&
                     controllers.Pointer.CanStartText(e))
            {
                return;
            }
            else if (controllers.ImageSelection.Bounds is not null && !controllers.ImageSelection.IsPromptOpen &&
                     controllers.TextSelection.HasSelection && !controllers.Pointer.AltHeld &&
                     controllers.Pointer.IsInsideTextScope(e))
            {
                controllers.TextSelection.Dismiss();
                setCursor(Cursors.Cross);
                e.Handled = true;
                return;
            }
            else if (!TryDismissImageSelection())
            {
                e.Handled = true;
                return;
            }
        }
        if (!controllers.TextSelection.HasSelection) return;
        if (OverlayVisualResources.IsWithin(e.OriginalSource as DependencyObject, visual.TextSelection.Toolbar.Surface)) return;
        if (!isChrome && controllers.Pointer.CanStartText(e)) return;
        controllers.TextSelection.Dismiss();
    }

    internal bool TryHandleShortcut(Key key, ModifierKeys modifiers)
    {
        // A click also focuses its button, so only a button reached with Tab or arrows owns Enter; after a click,
        // Enter keeps meaning Search. A faded-out tray stays focusable, so its hidden buttons never take Enter.
        if (key == Key.Enter && _focusMovedByKeyboard &&
            Keyboard.FocusedElement is ButtonBase { IsHitTestVisible: true }) return false;
        if (controllers.Zoom?.TryHandleShortcut(key, modifiers) == true ||
            controllers.Pen?.TryHandleShortcut(key, modifiers) == true) return true;
        if (OverlayShortcuts.SelectAll.Matches(key, modifiers)) return TrySelectWholeScreen();
        if (controllers.TextSelection.TryHandleShortcut(key, modifiers)) return true;
        if (controllers.ImageSelection.Bounds is not null || controllers.ImageSelection.IsPromptOpen)
            return controllers.ImageSelection.TryHandleShortcut(key, modifiers);
        if (controllers.Music.TryHandleShortcut(key, modifiers) ||
            controllers.Widget.TryHandleShortcut(key, modifiers)) return true;
        if (!controllers.ActionTray.IsShown) return false;
        if (controllers.Provider.IsOpen)
            return KeyboardShortcut.Digit(key, modifiers) is { } number && controllers.Provider.TryChooseFromKeyboard(number);
        if (OverlayShortcuts.ProviderMenu.Matches(key, modifiers)) return controllers.Provider.TryToggleFromKeyboard();
        if (OverlayShortcuts.ScreenTranslation.Matches(key, modifiers))
            return KeyboardShortcut.Press(visual.TranslationAction.Button);
        return OverlayShortcuts.MusicRecognition.Matches(key, modifiers) && KeyboardShortcut.Press(visual.Music.Button);
    }

    // The ask prompt keeps its own editing keys, and a key pressed mid-drag must not act on a half-drawn selection.
    private bool CanUseShortcuts() =>
        !modes.IsFinished &&
        Keyboard.FocusedElement is not TextBoxBase &&
        Mouse.LeftButton != MouseButtonState.Pressed &&
        Mouse.RightButton != MouseButtonState.Pressed;

    // Typing over the bare screen asks a question of its own; Ctrl+A first asks about the screen. Only a letter
    // starts it: digits belong to the action tray, even one whose action is hidden and so leaves its key unhandled.
    private bool TryStartBareQuestion(string text)
    {
        if (controllers.ImageSelection.Bounds is not null || !controllers.ImageSelection.CanAsk ||
            controllers.TextSelection.IsActionMenuOpen || !modes.CanAcceptPointerInput() ||
            text.Length == 0 || !char.IsLetter(text[0])) return false;
        controllers.Provider.SetOpen(false);
        selectionStarted();
        if (controllers.ImageSelection.TryStartQuestion(text)) return true;
        restoreSelectionChrome();
        return false;
    }

    private bool TryStepBack()
    {
        if (controllers.Debug.IsOpen)
        {
            modes.SetDebugPanelOpen(false);
            return true;
        }
        if (controllers.Provider.IsOpen)
        {
            controllers.Provider.SetOpen(false);
            return true;
        }
        // A question typed over the bare screen returns to it, even after the screen was added to the question.
        if (controllers.ImageSelection.IsBareQuestion ? TryDismissImageSelection() : controllers.ImageSelection.CloseAskPrompt())
        {
            Keyboard.Focus(focusRoot);
            return true;
        }
        if (controllers.TextSelection.IsActionMenuOpen)
        {
            controllers.TextSelection.Dismiss();
            setCursor(Cursors.Cross);
            return true;
        }
        if (controllers.Translation.HandleEscape() || controllers.Widget.TryGoBack() || TryDismissImageSelection()) return true;
        // Zoom is undone last, after whatever was opened on the zoomed screen; mid-stroke Escape still cancels.
        return controllers.Pointer.ActiveGesture == ActivePointerGesture.None && !controllers.Pointer.IsActionSelection &&
               controllers.Zoom?.TryReset() == true;
    }

    private bool TrySelectWholeScreen()
    {
        // An open question keeps what it asks about: a selection's question already holds its image, and a bare
        // question adds the screen with its chip, since Ctrl+A in its text field selects the text instead.
        if (!modes.CanAcceptPointerInput() || controllers.ImageSelection.IsPromptOpen) return false;
        controllers.Provider.SetOpen(false);
        selectionStarted();
        controllers.ImageSelection.SelectWholeScreen();
        return true;
    }

    private bool TryDismissImageSelection()
    {
        if ((controllers.ImageSelection.Bounds is null && !controllers.ImageSelection.IsBareQuestion) ||
            !modes.CanAcceptPointerInput())
            return false;
        controllers.ImageSelection.Dismiss();
        // Esc can arrive while a right press is still pending; the router must drop it along with the capture.
        controllers.Pointer.Cancel();
        controllers.Selection.Cancel();
        if (modes.Mode == OverlayInteractionMode.TranslationShown)
            modes.TransitionTo(OverlayInteractionMode.Selecting);
        restoreSelectionChrome();
        return true;
    }
}
