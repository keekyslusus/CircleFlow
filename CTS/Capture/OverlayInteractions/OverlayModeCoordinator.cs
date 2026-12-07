using System.Windows;
using System.Windows.Input;

namespace CircleToSearch.Capture.OverlayInteractions;

internal sealed class OverlayModeCoordinator(
    OverlayInteractionState interaction,
    OverlayControllers controllers,
    BottomOverlayVisual bottom,
    Action<Cursor> setCursor,
    Action restoreSelectionChrome,
    Action fadeToDesktop,
    Action clearDeferredDesktopFade)
{
    internal OverlayInteractionMode Mode => interaction.Mode;

    internal bool IsFinished => interaction.IsFinished;

    internal bool CanAcceptPointerInput() =>
        !controllers.ImageSelection.IsCompleting &&
        (interaction.CanAcceptSelectionInput ||
         (controllers.Translation.IsImageShown && interaction.Mode == OverlayInteractionMode.TranslationShown));

    internal void SetDebugPanelOpen(bool open)
    {
        controllers.Debug.SetOpen(open);
        if (open) controllers.Provider.SetOpen(false);
        controllers.ImageText.SetAvailable(!open &&
            interaction.Mode is (OverlayInteractionMode.Selecting or OverlayInteractionMode.TranslationShown));
    }

    internal void TransitionTo(OverlayInteractionMode target)
    {
        if (!interaction.TransitionTo(target)) return;
        if (target is not OverlayInteractionMode.Selecting and not OverlayInteractionMode.TranslationShown)
            controllers.ImageText.SetAvailable(false);
        switch (target)
        {
            case OverlayInteractionMode.WidgetLoading:
            case OverlayInteractionMode.WidgetResult:
                var deferFadeForHold = target == OverlayInteractionMode.WidgetLoading &&
                                       controllers.Pointer.ActiveGesture == ActivePointerGesture.Lasso;
                controllers.ImageSelection.Dismiss();
                controllers.Pointer.Cancel();
                controllers.TextSelection.Dismiss();
                controllers.Provider.SetOpen(false);
                controllers.Debug.SetOpen(false);
                bottom.Root.Visibility = Visibility.Visible;
                SetConflictingControlsEnabled(target == OverlayInteractionMode.WidgetResult);
                controllers.Translation.SetActionEnabled(false);
                if (target == OverlayInteractionMode.WidgetLoading)
                    restoreSelectionChrome();
                if (!deferFadeForHold) fadeToDesktop();
                setCursor(Cursors.Arrow);
                break;
            case OverlayInteractionMode.Listening:
                controllers.ImageSelection.Dismiss();
                controllers.Pointer.Cancel();
                controllers.TextSelection.Dismiss();
                controllers.Translation.SetActionEnabled(false);
                controllers.Music.ShowListening();
                setCursor(Cursors.Arrow);
                fadeToDesktop();
                break;
            case OverlayInteractionMode.MusicResult:
                controllers.Pointer.Cancel();
                controllers.Translation.SetActionEnabled(false);
                setCursor(Cursors.Arrow);
                break;
            case OverlayInteractionMode.Selecting:
                clearDeferredDesktopFade();
                controllers.Widget.DismissResult();
                controllers.Music.DismissResult();
                controllers.Translation.DismissStateCard();
                controllers.Selection.RestoreSelectionVisuals();
                SetConflictingControlsEnabled(true);
                controllers.Translation.SetActionEnabled(true);
                setCursor(Cursors.Cross);
                break;
            case OverlayInteractionMode.TranslationConsent:
            case OverlayInteractionMode.TranslationResult:
            case OverlayInteractionMode.Translating:
            case OverlayInteractionMode.TranslationShown:
                controllers.Pointer.Cancel();
                controllers.TextSelection.Dismiss();
                controllers.Provider.SetOpen(false);
                controllers.Debug.SetOpen(false);
                SetConflictingControlsEnabled(false);
                controllers.Translation.SetActionEnabled(
                    target is OverlayInteractionMode.Translating or OverlayInteractionMode.TranslationShown);
                setCursor(Cursors.Arrow);
                break;
            case OverlayInteractionMode.Closing:
                controllers.ImageSelection.Dismiss();
                controllers.Pointer.Cancel();
                controllers.TextSelection.Dismiss();
                controllers.Translation.CancelForClosing();
                controllers.Provider.SetOpen(false);
                controllers.Debug.SetOpen(false);
                controllers.Toast.SettleForClosing();
                controllers.SelectionHint.SettleForClosing();
                bottom.LayoutTransitions.Settle();
                bottom.TrayTransitions.Settle();
                controllers.Translation.SetActionEnabled(false);
                break;
        }
        if (target is OverlayInteractionMode.Selecting or OverlayInteractionMode.TranslationShown)
            controllers.ImageText.SetAvailable(!controllers.Debug.IsOpen);
        if (target == OverlayInteractionMode.Closing) controllers.InputLanguage.Dispose();
        controllers.QrCodes.SetAvailable(target == OverlayInteractionMode.Selecting);
        controllers.ImageSelection.Refresh(target);
    }

    private void SetConflictingControlsEnabled(bool enabled)
    {
        controllers.Provider.SetEnabled(enabled);
        controllers.Music.SetEnabled(enabled);
    }
}
