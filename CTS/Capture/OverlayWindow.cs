using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CircleToSearch.Capture.OverlayInteractions;
using CircleToSearch.Interop;
using CircleToSearch.MusicRecognition;
using CircleToSearch.MusicRecognition.Audio;
using CircleToSearch.Search;
using CircleToSearch.Ui;
using CircleToSearch.Ui.Effects;
using CircleToSearch.Translation;
using GdiBitmap = System.Drawing.Bitmap;
using GdiPoint = System.Drawing.Point;
using GdiRectangle = System.Drawing.Rectangle;

namespace CircleToSearch.Capture;

public enum OverlayExitFade
{
    // Window-level opacity: turns the window layered mid-flight, which composites black
    // on some setups (reproduced in FadeCaptureTests). Kept only for the capture harness.
    Window,

    // Window created with AllowsTransparency; only the root grid fades. Production default.
    Root,

    // Opaque window; dim/lasso/chip fade away, the frozen frame stays until close.
    DimLayers,
}

public sealed class OverlayWindow : Window
{
    private static readonly TimeSpan ForegroundCheckInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ExitFadeDuration = TimeSpan.FromMilliseconds(160);
    private const string InputLanguageSwitcherWindowClass = "Shell_InputSwitchTopLevelWindow";

    private readonly GdiBitmap _frame;
    private readonly BitmapSource _capturedImage;
    private readonly OverlayVisual _visual;
    private readonly OverlayExitFade _exitFade;
    private readonly bool _clickThroughOnCancel;
    private readonly Point? _entranceOrigin;
    private readonly Action<IOverlayCommand>? _publishCommand;
    private readonly UiStrings _strings;
    private readonly OverlayInteractionState _interaction = new();
    private readonly OverlayControllers _controllers;
    private readonly SelectionOverlayController _selection;
    private readonly ImageSelectionOverlayController _imageSelection;
    private readonly TextSelectionOverlayController _textSelection;
    private readonly PointerGestureRouter _pointer;
    private readonly OverlayImageTextCoordinator _imageText;
    private readonly KeyboardInputLanguageSource _inputLanguage;
    private readonly KeyboardLanguageSnapshot _initialInputLanguage;
    private readonly ScreenTranslationOverlayController _translation;
    private readonly ProviderMenuController _provider;
    private readonly MusicOverlayController _music;
    private readonly WidgetOverlayController _widget;
    private readonly ActionTrayOverlayController _actionTray;
    private readonly ToastOverlayController _toast;
    private readonly DebugOverlayController _debug;
    private readonly SelectionHintOverlayController _selectionHint;
    private readonly QrCodeOverlayController _qrCodes;
    private readonly OverlayZoomController? _zoom;
    private readonly OverlayPenController? _pen;
    private bool _cancelPublished;
    private bool _exitFadeStarted;
    private bool _entranceRipplePending;
    private bool _resourcesDisposed;
    private bool _focusMovedByKeyboard;
    private bool _shutdownFinished;
    private DispatcherTimer? _inputSwitcherCheck;

    internal OverlayInteractionMode Mode => _interaction.Mode;

    internal bool FrameTransferred { get; private set; }

    internal bool ShutdownDispatcherOnClose { get; set; } = true;

    internal OverlayVisual VisualState => _visual;

    public OverlayOutcome? Outcome { get; private set; }

    internal OverlayWindow(
        GdiBitmap frame,
        GdiRectangle monitor,
        GdiRectangle workArea,
        double scale,
        OverlayOptions options,
        UiStrings strings,
        IOverlayControllerFactory controllerFactory,
        bool allowsTransparency = true,
        OverlayExitFade exitFade = OverlayExitFade.Root,
        bool clickThroughOnCancel = true,
        bool overscan = true,
        GdiPoint? entranceOrigin = null,
        IReadOnlyList<SearchProviderDescriptor>? providers = null,
        string? initialProviderId = null,
        Action<IOverlayCommand>? publishCommand = null,
        string? ocrLanguageTag = null,
        string translationTargetLanguageTag = "en",
        KeyboardLanguageSnapshot inputLanguage = default,
        string textSearchEngineId = TextSearchEngines.MatchImageSearch,
        SelectionToolbarAction hiddenToolbarActions = SelectionToolbarAction.None,
        bool scanQrCodes = false,
        bool zoom = false,
        bool pen = false,
        bool cloudTextRecognition = false)
    {
        _frame = frame;
        _exitFade = exitFade;
        _clickThroughOnCancel = clickThroughOnCancel;
        _publishCommand = publishCommand;
        _strings = strings;
        _initialInputLanguage = inputLanguage;
        _entranceOrigin = entranceOrigin is null
            ? null
            : new Point(
                (entranceOrigin.Value.X - monitor.Left) / scale + (overscan ? 1 : 0),
                (entranceOrigin.Value.Y - monitor.Top) / scale + (overscan ? 1 : 0));
        var availableProviders = providers ?? [];
        var selectedProviderId = initialProviderId ?? string.Empty;

        ConfigureWindow(monitor, scale, strings, allowsTransparency, overscan);
        var frameSource = CreateFrozenFrame(frame);
        _capturedImage = frameSource;
        var visualSize = new Size(Width, Height);
        var taskbarInsets = TaskbarInsets(monitor, workArea, scale, overscan);
        _visual = OverlayVisualFactory.CreateRoot(
            frameSource,
            visualSize,
            taskbarInsets.Bottom + FloatingToolbarLayout.BottomActionsMargin,
            SystemTheme.IsLight(),
            strings,
            availableProviders,
            availableProviders.Count == 0 ? null : selectedProviderId,
            taskbarInsets);
        if (overscan) _visual.Selection.Screenshot.Margin = new Thickness(1);
        Content = new AdornerDecorator { Child = _visual.Root };

        try
        {
            _controllers = controllerFactory.Create(new OverlayControllerContext(
                _visual,
                this,
                monitor,
                scale,
                options,
                overscan,
                availableProviders,
                selectedProviderId,
                strings,
                _publishCommand,
                CreateSelectionCopy,
                () => _interaction.CanAcceptSelectionInput,
                CanAcceptPointerInput,
                CanStartSelection,
                OnSelectionStarted,
                OnSelectionCompleted,
                OnSelectionRejected,
                OnSelectionHoldCompleted,
                () => !_interaction.IsFinished,
                providerId => _publishCommand?.Invoke(new ProviderSelected(providerId)),
                () => Mode,
                StartMusicRecognition,
                CancelMusicRecognition,
                scenario => _publishCommand?.Invoke(new MusicDebugScenarioSelected(scenario)),
                HandleMusicResultCommand,
                ApplyModeTransition,
                ocrLanguageTag,
                translationTargetLanguageTag,
                inputLanguage,
                () => CancelInternal(),
                OnSelectionDrawn,
                textSearchEngineId,
                hiddenToolbarActions,
                scanQrCodes,
                zoom,
                pen,
                cloudTextRecognition));
        }
        catch
        {
            DisposeUnownedVisualResources();
            Content = null;
            throw;
        }
        _selection = _controllers.Selection;
        _imageSelection = _controllers.ImageSelection;
        _textSelection = _controllers.TextSelection;
        _pointer = _controllers.Pointer;
        _imageText = _controllers.ImageText;
        _inputLanguage = _controllers.InputLanguage;
        _translation = _controllers.Translation;
        _provider = _controllers.Provider;
        _music = _controllers.Music;
        _widget = _controllers.Widget;
        _actionTray = _controllers.ActionTray;
        _toast = _controllers.Toast;
        _debug = _controllers.Debug;
        _selectionHint = _controllers.SelectionHint;
        _qrCodes = _controllers.QrCodes;
        _zoom = _controllers.Zoom;
        if (_zoom is not null) _zoom.ZoomedChanged += OnZoomedChanged;
        _pen = _controllers.Pen;

        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewTextInput += OnPreviewTextInput;
        PreviewMouseUp += OnPreviewMouseUp;
        PreviewMouseDown += OnPreviewMouseDown;
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        Deactivated += OnDeactivated;
        Activated += OnActivated;
        Closed += OnClosed;
        Dispatcher.ShutdownStarted += OnDispatcherShutdownStarted;
    }

    internal OverlayWindow(
        GdiBitmap frame,
        GdiRectangle monitor,
        GdiRectangle workArea,
        double scale,
        OverlayLaunchOptions options,
        Action<IOverlayCommand> publishCommand,
        IOverlayControllerFactory controllerFactory,
        bool allowsTransparency = true,
        OverlayExitFade exitFade = OverlayExitFade.Root,
        bool clickThroughOnCancel = true,
        bool overscan = true,
        GdiPoint? entranceOrigin = null)
        : this(
            frame,
            monitor,
            workArea,
            scale,
            options.CaptureOptions,
            options.Strings,
            controllerFactory,
            allowsTransparency,
            exitFade,
            clickThroughOnCancel,
            overscan,
            entranceOrigin,
            options.Providers,
            options.InitialProviderId,
            publishCommand,
            options.SessionOptions.OcrLanguageTag,
            options.SessionOptions.TranslationTargetLanguageTag,
            options.SessionOptions.InputLanguage,
            options.SessionOptions.TextSearchEngineId,
            options.SessionOptions.HiddenToolbarActions,
            options.SessionOptions.ScanQrCodes,
            options.SessionOptions.Zoom,
            options.SessionOptions.Pen,
            options.SessionOptions.CloudTextRecognition)
    {
    }

    public void CancelFromCoordinator() => Dispatcher.BeginInvoke(new Action(() => CancelInternal()));

    internal void SetDebugPanelOpen(bool open)
    {
        _debug.SetOpen(open);
        if (open) _provider.SetOpen(false);
        _imageText.SetAvailable(!open && Mode is (OverlayInteractionMode.Selecting or OverlayInteractionMode.TranslationShown));
    }

    internal bool IsOverlayChromeInteraction(object? originalSource, Point windowPoint)
    {
        var hit = InputHitTest(windowPoint) as DependencyObject;
        return OverlayVisualResources.IsWithin(originalSource as DependencyObject, _visual.Bottom.Root) ||
               OverlayVisualResources.IsWithin(originalSource as DependencyObject, _visual.Debug.Panel) ||
               OverlayVisualResources.IsWithin(originalSource as DependencyObject, _visual.TextSelection.Toolbar.Surface) ||
               OverlayVisualResources.IsWithin(originalSource as DependencyObject, _visual.ImageSelection.Toolbar.Surface) ||
               OverlayVisualResources.IsWithin(originalSource as DependencyObject, _visual.QrCodes.Layer) ||
               OverlayVisualResources.IsWithin(hit, _visual.Bottom.Root) ||
               OverlayVisualResources.IsWithin(hit, _visual.Debug.Panel) ||
               OverlayVisualResources.IsWithin(hit, _visual.TextSelection.Toolbar.Surface) ||
               OverlayVisualResources.IsWithin(hit, _visual.ImageSelection.Toolbar.Surface) ||
               OverlayVisualResources.IsWithin(hit, _visual.QrCodes.Layer) ||
               _visual.Bottom.Root.IsMouseOver ||
               _visual.Debug.Panel.IsMouseOver ||
               _visual.TextSelection.Toolbar.Surface.IsMouseOver ||
               _visual.ImageSelection.Toolbar.Surface.IsMouseOver ||
               _visual.QrCodes.Layer.IsMouseOver;
    }

    internal void ShowListening()
    {
        if (_interaction.IsFinished || Mode == OverlayInteractionMode.Listening) return;
        if (Mode != OverlayInteractionMode.Selecting && Mode != OverlayInteractionMode.MusicResult) return;
        ApplyModeTransition(OverlayInteractionMode.Listening);
    }

    internal void ReportAudio(MusicVisualizationFrame frame) => _music.ReportAudio(frame);

    internal void ShowWidgetResult(VisualSearchPreparationOutcome outcome)
        => _widget.ShowResult(outcome);

    internal void ShowMusicResult(MusicRecognitionOutcome outcome)
    {
        if (_interaction.IsFinished || Mode != OverlayInteractionMode.Listening ||
            outcome.Status == MusicRecognitionStatus.Canceled) return;
        ApplyModeTransition(OverlayInteractionMode.MusicResult);
        _music.ShowResult(outcome);
    }

    internal bool IsActionTrayInteraction(object? originalSource, Point windowPoint) =>
        IsOverlayChromeInteraction(originalSource, windowPoint);

    internal void ShowTranslation(ScreenTranslationResult result) => _translation.ShowResult(result);

    internal void ShowTranslationFailure(Guid requestId, TranslationFailure failure) =>
        _translation.ShowFailure(requestId, failure);

    internal void CloseFromSession()
    {
        if (_exitFadeStarted || Dispatcher.HasShutdownStarted) return;
        if (_interaction.IsFinished) FinishShutdown();
        else CancelInternal(publish: false);
    }

    private void ConfigureWindow(
        GdiRectangle monitor,
        double scale,
        UiStrings strings,
        bool allowsTransparency,
        bool overscan)
    {
        Title = strings.PluginTitle;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = true;
        Cursor = Cursors.Cross;
        Left = monitor.Left / scale;
        Top = monitor.Top / scale;
        Width = monitor.Width / scale;
        Height = monitor.Height / scale;
        Background = CreateFrozenSolidBrush(
            allowsTransparency ? PluginPalette.Transparent : PluginPalette.OpaqueBlack);
        // Layered, not DWM-composed: with a window that WPF presents through D3D9, the whole desktop on some
        // AMD drivers drops to 16 Hz for seconds at a time, while a layered one never stalls.
        if (allowsTransparency) AllowsTransparency = true;
        if (!overscan) return;
        Left -= 1;
        Top -= 1;
        Width += 2;
        Height += 2;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Activate();
        Keyboard.Focus(this);
        _actionTray.ShowEntrance();
        _qrCodes.Start();
        QueueEntranceRipple();
        _inputLanguage.Attach(this, _initialInputLanguage);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down) _focusMovedByKeyboard = true;
        if (_publishCommand is not null &&
            e.Key == Key.D &&
            Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            SetDebugPanelOpen(!_debug.IsOpen);
            e.Handled = true;
            return;
        }
        if (CanUseShortcuts() && !e.IsRepeat && TryHandleShortcut(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Escape) return;
        if (!TryStepBack()) CancelInternal();
        e.Handled = true;
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (CanUseShortcuts() && (_imageSelection.TryTypeQuestion(e.Text) || TryStartBareQuestion(e.Text)))
            e.Handled = true;
    }

    // Typing over the bare screen asks a question of its own; Ctrl+A first asks about the screen. Only a letter
    // starts it: digits belong to the action tray, even one whose action is hidden and so leaves its key unhandled.
    private bool TryStartBareQuestion(string text)
    {
        if (_imageSelection.Bounds is not null || !_imageSelection.CanAsk || _textSelection.IsActionMenuOpen ||
            !CanAcceptPointerInput() || text.Length == 0 || !char.IsLetter(text[0])) return false;
        _provider.SetOpen(false);
        OnSelectionStarted();
        if (_imageSelection.TryStartQuestion(text)) return true;
        RestoreSelectionChrome();
        return false;
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e) => _focusMovedByKeyboard = false;

    // The ask prompt keeps its own editing keys, and a key pressed mid-drag must not act on a half-drawn selection.
    private bool CanUseShortcuts() =>
        !_interaction.IsFinished &&
        Keyboard.FocusedElement is not TextBoxBase &&
        Mouse.LeftButton != MouseButtonState.Pressed &&
        Mouse.RightButton != MouseButtonState.Pressed;

    internal bool TryHandleShortcut(Key key, ModifierKeys modifiers)
    {
        // A click also focuses its button, so only a button reached with Tab or arrows owns Enter; after a click,
        // Enter keeps meaning Search. A faded-out tray stays focusable, so its hidden buttons never take Enter.
        if (key == Key.Enter && _focusMovedByKeyboard &&
            Keyboard.FocusedElement is ButtonBase { IsHitTestVisible: true }) return false;
        if (_zoom?.TryHandleShortcut(key, modifiers) == true ||
            _pen?.TryHandleShortcut(key, modifiers) == true) return true;
        if (OverlayShortcuts.SelectAll.Matches(key, modifiers)) return TrySelectWholeScreen();
        if (_textSelection.TryHandleShortcut(key, modifiers)) return true;
        if (_imageSelection.Bounds is not null || _imageSelection.IsPromptOpen)
            return _imageSelection.TryHandleShortcut(key, modifiers);
        if (_music.TryHandleShortcut(key, modifiers) ||
            _widget.TryHandleShortcut(key, modifiers)) return true;
        if (!_actionTray.IsShown) return false;
        if (_provider.IsOpen)
            return KeyboardShortcut.Digit(key, modifiers) is { } number && _provider.TryChooseFromKeyboard(number);
        if (OverlayShortcuts.ProviderMenu.Matches(key, modifiers)) return _provider.TryToggleFromKeyboard();
        if (OverlayShortcuts.ScreenTranslation.Matches(key, modifiers))
            return KeyboardShortcut.Press(_visual.TranslationAction.Button);
        return OverlayShortcuts.MusicRecognition.Matches(key, modifiers) && KeyboardShortcut.Press(_visual.Music.Button);
    }

    // Mouse Back mirrors Escape but never closes the overlay: side buttons are easy to press by accident.
    // Where Escape would close it from a result card, Back returns to selecting instead.
    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.XButton1) return;
        e.Handled = true;
        if (_interaction.IsFinished ||
            e.LeftButton == MouseButtonState.Pressed ||
            e.RightButton == MouseButtonState.Pressed ||
            TryStepBack()) return;
        if (!_music.TryCloseResult()) _widget.TryCloseResult();
    }

    private bool TryStepBack()
    {
        if (_debug.IsOpen)
        {
            SetDebugPanelOpen(false);
            return true;
        }
        if (_provider.IsOpen)
        {
            _provider.SetOpen(false);
            return true;
        }
        // A question typed over the bare screen returns to it, even after the screen was added to the question.
        if (_imageSelection.IsBareQuestion ? TryDismissImageSelection() : _imageSelection.CloseAskPrompt())
        {
            Keyboard.Focus(this);
            return true;
        }
        if (_textSelection.IsActionMenuOpen)
        {
            _textSelection.Dismiss();
            Cursor = Cursors.Cross;
            return true;
        }
        if (_translation.HandleEscape() || _widget.TryGoBack() || TryDismissImageSelection()) return true;
        // Zoom is undone last, after whatever was opened on the zoomed screen; mid-stroke Escape still cancels.
        return _pointer.ActiveGesture == ActivePointerGesture.None && !_pointer.IsActionSelection &&
               _zoom?.TryReset() == true;
    }

    private bool TrySelectWholeScreen()
    {
        // An open question keeps what it asks about: a selection's question already holds its image, and a bare
        // question adds the screen with its chip, since Ctrl+A in its text field selects the text instead.
        if (!CanAcceptPointerInput() || _imageSelection.IsPromptOpen) return false;
        _provider.SetOpen(false);
        OnSelectionStarted();
        _imageSelection.SelectWholeScreen();
        return true;
    }

    private bool CanStartSelection(object? originalSource, Point point)
    {
        var actionInteraction = IsOverlayChromeInteraction(originalSource, point);
        if (_provider.IsOpen && !actionInteraction)
        {
            _provider.SetOpen(false);
            return false;
        }
        return CanAcceptPointerInput() && !actionInteraction;
    }

    private bool CanAcceptPointerInput() =>
        _imageSelection?.IsCompleting != true &&
        (_interaction.CanAcceptSelectionInput ||
        (_translation.IsImageShown && Mode == OverlayInteractionMode.TranslationShown));

    private void OnSelectionStarted()
    {
        _imageSelection.Dismiss();
        _textSelection.Dismiss();
        if (Mode == OverlayInteractionMode.TranslationShown)
        {
            _translation.CommitVisibleImage();
            ApplyModeTransition(OverlayInteractionMode.Selecting);
        }
        HideSelectionChrome();
    }

    private void OnSelectionDrawn()
    {
        if (!_pointer.IsActionSelection)
            _publishCommand?.Invoke(new VisualSelectionStarted(_provider.SelectedProviderId));
    }

    private void OnSelectionCompleted(GdiRectangle bounds)
    {
        if (_interaction.IsFinished) return;
        if (_pointer.IsActionSelection && _pointer.ActiveGesture == ActivePointerGesture.Lasso)
        {
            _imageSelection.Select(bounds);
            return;
        }
        if (_widget.TryStart(_provider.SelectedProviderId, bounds)) return;
        var waitForSelectionHold = _pointer.ActiveGesture == ActivePointerGesture.Lasso;
        var usesCapturedImage = ReferenceEquals(_visual.Selection.Screenshot.Source, _capturedImage);
        var selection = usesCapturedImage ? new SelectionOutcome(bounds, _frame) : CreateSelectionCopy(bounds);
        FrameTransferred = usesCapturedImage;
        ApplyModeTransition(OverlayInteractionMode.Closing);
        if (_publishCommand is null) Outcome = OverlayOutcome.VisualSelection(selection);
        else
        {
            try { _publishCommand(new VisualSelection(selection, _provider.SelectedProviderId)); }
            catch
            {
                selection.Dispose();
                throw;
            }
        }
        if (!waitForSelectionHold) FinishShutdown();
    }

    private static readonly TimeSpan SelectionExitFadeDuration = TimeSpan.FromMilliseconds(240);
    private bool _fadeScreenshotAfterUnzoom;

    private void OnSelectionHoldCompleted()
    {
        if (Mode is OverlayInteractionMode.WidgetLoading or OverlayInteractionMode.WidgetResult)
            FadeToDesktop();
        else if (Mode == OverlayInteractionMode.Closing)
            BeginSelectionExitFade();
    }

    private void BeginSelectionExitFade()
    {
        if (_exitFadeStarted) return;
        _exitFadeStarted = true;
        if (!IsVisible || !OverlayVisualResources.AnimationsEnabled())
        {
            FinishShutdown();
            return;
        }

        if (_clickThroughOnCancel) MakeClickThrough();
        IsHitTestVisible = false;
        _actionTray.BeginExit();
        _selection.BeginSelectionExitFade(SelectionExitFadeDuration, FinishShutdown);
    }

    // The screenshot fades out to the live desktop, which is never zoomed, so the dim and its cutout left over it
    // glide back to where they belong on that desktop. While zooming out, keep the screenshot opaque so the 1x live
    // desktop does not ghost through the magnified screenshot; fade it once the unzoom aligns with the desktop.
    private void FadeToDesktop()
    {
        var waitForUnzoom = _zoom is { IsZoomed: true };
        if (waitForUnzoom) _zoom!.Unzoom();
        _fadeScreenshotAfterUnzoom = waitForUnzoom;
        _selection.FadeSelectionVisuals(fadeScreenshot: !waitForUnzoom);
    }

    private void OnZoomedChanged(bool zoomed)
    {
        if (zoomed || !_fadeScreenshotAfterUnzoom) return;
        _fadeScreenshotAfterUnzoom = false;
        if (Mode is OverlayInteractionMode.WidgetLoading or OverlayInteractionMode.WidgetResult or OverlayInteractionMode.Listening)
            _selection.FadeScreenshotToDesktop();
    }

    private void OnSelectionRejected()
    {
        if (_interaction.IsFinished || Mode != OverlayInteractionMode.Selecting) return;
        if (_imageSelection.Bounds is null && !_imageSelection.IsBareQuestion) RestoreSelectionChrome();
        _toast.Show(new ToastNotification(_strings.SelectionTooSmall, ToastTone.Error));
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        var windowsShortcut = Keyboard.Modifiers.HasFlag(ModifierKeys.Windows);
        Dispatcher.BeginInvoke(() =>
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero || IsInputLanguageSwitcherWindow(foreground))
            {
                StartInputSwitcherCheck();
                return;
            }
            CancelIfStillInactive(honorChrome: !windowsShortcut);
        }, DispatcherPriority.ContextIdle);
    }

    private void OnActivated(object? sender, EventArgs e) => StopInputSwitcherCheck();

    private void StartInputSwitcherCheck()
    {
        if (_inputSwitcherCheck is not null || _resourcesDisposed) return;
        _inputSwitcherCheck = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = ForegroundCheckInterval,
        };
        _inputSwitcherCheck.Tick += OnInputSwitcherCheck;
        _inputSwitcherCheck.Start();
    }

    private void OnInputSwitcherCheck(object? sender, EventArgs e)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || IsInputLanguageSwitcherWindow(foreground)) return;
        StopInputSwitcherCheck();
        if (foreground == new WindowInteropHelper(this).Handle) return;
        if (!IsActive) CancelIfStillInactive(honorChrome: false);
    }

    private void StopInputSwitcherCheck()
    {
        if (_inputSwitcherCheck is null) return;
        _inputSwitcherCheck.Stop();
        _inputSwitcherCheck.Tick -= OnInputSwitcherCheck;
        _inputSwitcherCheck = null;
    }

    private static bool IsInputLanguageSwitcherWindow(IntPtr window)
    {
        var className = new System.Text.StringBuilder(64);
        return NativeMethods.GetClassNameW(window, className, className.Capacity) > 0 &&
               string.Equals(className.ToString(), InputLanguageSwitcherWindowClass,
                   StringComparison.Ordinal);
    }

    private void CancelIfStillInactive(bool honorChrome = true)
    {
        if (_interaction.IsFinished || IsActive) return;
        if (honorChrome && IsOverlayChromeInteraction(null, Mouse.GetPosition(this))) return;
        CancelInternal();
    }

    private void StartMusicRecognition()
    {
        if (Mode == OverlayInteractionMode.WidgetResult)
            ApplyModeTransition(OverlayInteractionMode.Selecting);
        SetDebugPanelOpen(false);
        if (_publishCommand is null)
        {
            ApplyModeTransition(OverlayInteractionMode.Closing);
            Outcome = OverlayOutcome.MusicRecognition();
            IsHitTestVisible = false;
            FinishShutdown();
            return;
        }
        ApplyModeTransition(OverlayInteractionMode.Listening);
        _publishCommand(new StartMusicRecognition());
    }

    private void CancelMusicRecognition()
    {
        PublishCancel();
        CancelInternal(publish: false);
    }

    private void HandleMusicResultCommand(IOverlayCommand command)
    {
        if (_interaction.IsFinished) return;
        if (command is DismissMusicResult && Mode == OverlayInteractionMode.MusicResult)
            ApplyModeTransition(OverlayInteractionMode.Selecting);
        else if (command is RetryMusicRecognition && Mode == OverlayInteractionMode.MusicResult)
            ApplyModeTransition(OverlayInteractionMode.Listening);
        _publishCommand?.Invoke(command);
    }

    private void ApplyModeTransition(OverlayInteractionMode target)
    {
        if (!_interaction.TransitionTo(target)) return;
        if (target is not OverlayInteractionMode.Selecting and not OverlayInteractionMode.TranslationShown)
            _imageText.SetAvailable(false);
        switch (target)
        {
            case OverlayInteractionMode.WidgetLoading:
            case OverlayInteractionMode.WidgetResult:
                var deferFadeForHold = target == OverlayInteractionMode.WidgetLoading &&
                                       _pointer.ActiveGesture == ActivePointerGesture.Lasso;
                _imageSelection.Dismiss();
                _pointer.Cancel();
                _textSelection.Dismiss();
                _provider.SetOpen(false);
                _debug.SetOpen(false);
                _visual.Bottom.Root.Visibility = Visibility.Visible;
                SetConflictingControlsEnabled(target == OverlayInteractionMode.WidgetResult);
                _translation.SetActionEnabled(false);
                if (target == OverlayInteractionMode.WidgetLoading)
                    RestoreSelectionChrome();
                if (!deferFadeForHold) FadeToDesktop();
                Cursor = Cursors.Arrow;
                break;
            case OverlayInteractionMode.Listening:
                _imageSelection.Dismiss();
                _pointer.Cancel();
                _textSelection.Dismiss();
                _translation.SetActionEnabled(false);
                _music.ShowListening();
                Cursor = Cursors.Arrow;
                FadeToDesktop();
                break;
            case OverlayInteractionMode.MusicResult:
                _pointer.Cancel();
                _translation.SetActionEnabled(false);
                Cursor = Cursors.Arrow;
                break;
            case OverlayInteractionMode.Selecting:
                _fadeScreenshotAfterUnzoom = false;
                _widget.DismissResult();
                _music.DismissResult();
                _translation.DismissStateCard();
                _selection.RestoreSelectionVisuals();
                SetConflictingControlsEnabled(true);
                Cursor = Cursors.Cross;
                break;
            case OverlayInteractionMode.TranslationConsent:
            case OverlayInteractionMode.TranslationResult:
            case OverlayInteractionMode.Translating:
            case OverlayInteractionMode.TranslationShown:
                _pointer.Cancel();
                _textSelection.Dismiss();
                _provider.SetOpen(false);
                _debug.SetOpen(false);
                SetConflictingControlsEnabled(false);
                _translation.SetActionEnabled(target is OverlayInteractionMode.Translating or OverlayInteractionMode.TranslationShown);
                Cursor = Cursors.Arrow;
                break;
            case OverlayInteractionMode.Closing:
                _imageSelection.Dismiss();
                _pointer.Cancel();
                _textSelection.Dismiss();
                _translation.CancelForClosing();
                _provider.SetOpen(false);
                _debug.SetOpen(false);
                _toast.SettleForClosing();
                _selectionHint.SettleForClosing();
                _visual.Bottom.LayoutTransitions.Settle();
                _visual.Bottom.TrayTransitions.Settle();
                _translation.SetActionEnabled(false);
                break;
        }
        if (target is OverlayInteractionMode.Selecting or OverlayInteractionMode.TranslationShown)
            _imageText.SetAvailable(!_debug.IsOpen);
        if (target == OverlayInteractionMode.Closing) _inputLanguage.Dispose();
        _qrCodes.SetAvailable(target == OverlayInteractionMode.Selecting);
        _imageSelection.Refresh(target);
    }

    private void HideSelectionChrome()
    {
        _actionTray.HideForSelection();
        _qrCodes.SetSuppressed(true);
    }

    private void RestoreSelectionChrome()
    {
        _actionTray.Restore();
        _qrCodes.SetSuppressed(false);
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var isChrome = IsOverlayChromeInteraction(e.OriginalSource, e.GetPosition(this));
        // Drawing and text selection inside an open RMB selection keep that frame alive instead of dismissing it.
        // While a question is open its image is already taken, so a Ctrl press then neither draws nor dismisses.
        if ((_imageSelection.Bounds is not null || _imageSelection.IsBareQuestion) && !isChrome)
        {
            if (_pointer.PenHeld)
            {
                if (_pen?.CanDraw != true)
                {
                    e.Handled = true;
                    return;
                }
            }
            else if (!CanAcceptPointerInput())
            {
                e.Handled = true;
                return;
            }
            else if (_imageSelection.Bounds is not null && !_imageSelection.IsPromptOpen && _pointer.CanStartText(e))
            {
                return;
            }
            else if (_imageSelection.Bounds is not null && !_imageSelection.IsPromptOpen &&
                     _textSelection.HasSelection && !_pointer.AltHeld && _pointer.IsInsideTextScope(e))
            {
                _textSelection.Dismiss();
                Cursor = Cursors.Cross;
                e.Handled = true;
                return;
            }
            else if (!TryDismissImageSelection())
            {
                e.Handled = true;
                return;
            }
        }
        if (!_textSelection.HasSelection) return;
        if (OverlayVisualResources.IsWithin(e.OriginalSource as DependencyObject, _visual.TextSelection.Toolbar.Surface)) return;
        if (!isChrome && _pointer.CanStartText(e)) return;
        _textSelection.Dismiss();
    }

    private bool TryDismissImageSelection()
    {
        if ((_imageSelection.Bounds is null && !_imageSelection.IsBareQuestion) || !CanAcceptPointerInput())
            return false;
        _imageSelection.Dismiss();
        // Esc can arrive while a right press is still pending; the router must drop it along with the capture.
        _pointer.Cancel();
        _selection.Cancel();
        if (Mode == OverlayInteractionMode.TranslationShown)
            ApplyModeTransition(OverlayInteractionMode.Selecting);
        RestoreSelectionChrome();
        return true;
    }

    private void SetConflictingControlsEnabled(bool enabled)
    {
        _provider.SetEnabled(enabled);
        _music.SetEnabled(enabled);
        _translation.SetActionEnabled(true);
    }

    private void CancelInternal(bool publish = true)
    {
        if (_interaction.IsFinished) return;
        _exitFadeStarted = true;
        ApplyModeTransition(OverlayInteractionMode.Closing);
        if (publish && _publishCommand is not null) PublishCancel();
        if (!IsVisible || !OverlayVisualResources.AnimationsEnabled())
        {
            FinishShutdown();
            return;
        }

        var fade = Fade(1, 0);
        switch (_exitFade)
        {
            case OverlayExitFade.Root:
                fade.Completed += (_, _) => FinishShutdown();
                _visual.Root.BeginAnimation(OpacityProperty, fade);
                break;
            case OverlayExitFade.DimLayers:
                var completed = Fade(1, 0);
                completed.Completed += (_, _) => FinishShutdown();
                _visual.Selection.Dim.BeginAnimation(OpacityProperty, completed);
                _visual.Selection.Sheen.BeginAnimation(OpacityProperty, Fade(1, 0));
                _visual.Selection.Halo.BeginAnimation(OpacityProperty, Fade(1, 0));
                _visual.Selection.Accent.BeginAnimation(OpacityProperty, Fade(1, 0));
                _actionTray.BeginExit();
                break;
            default:
                fade.Completed += (_, _) => FinishShutdown();
                BeginAnimation(OpacityProperty, fade);
                break;
        }

        if (_clickThroughOnCancel) MakeClickThrough();
        IsHitTestVisible = false;
    }

    private void QueueEntranceRipple()
    {
        if (_entranceOrigin is null || _entranceRipplePending) return;
        _entranceRipplePending = true;
        CompositionTarget.Rendering += EmitEntranceRippleOnFirstFrame;
    }

    private void EmitEntranceRippleOnFirstFrame(object? sender, EventArgs e)
    {
        if (_interaction.IsFinished)
        {
            UnqueueEntranceRipple();
            return;
        }
        if (_visual.Effects.SceneRippleLayer.ActualWidth <= 0 ||
            _visual.Effects.SceneRippleLayer.ActualHeight <= 0) return;
        UnqueueEntranceRipple();
        _visual.Effects.SceneRipples.Emit(new SceneRippleRequest(
            _entranceOrigin!.Value,
            SceneRipplePreset.Entrance,
            1));
    }

    private void UnqueueEntranceRipple()
    {
        if (!_entranceRipplePending) return;
        _entranceRipplePending = false;
        CompositionTarget.Rendering -= EmitEntranceRippleOnFirstFrame;
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var style = NativeMethods.GetWindowLongW(hwnd, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLongW(hwnd, NativeMethods.GwlExStyle, style | NativeMethods.WsExTransparent);
    }

    private void FinishShutdown()
    {
        if (_shutdownFinished) return;
        _shutdownFinished = true;
        DisposeVisualResources();
        if (ShutdownDispatcherOnClose)
        {
            Dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) Close();
        }, DispatcherPriority.Background);
    }

    internal void ReleaseVisualTree()
    {
        _shutdownFinished = true;
        DisposeVisualResources();
        _visual.Selection.Screenshot.Source = null;
        _visual.Root.BeginAnimation(OpacityProperty, null);
        BeginAnimation(OpacityProperty, null);
        Content = null;
    }

    private void PublishCancel()
    {
        if (_cancelPublished) return;
        _cancelPublished = true;
        _publishCommand?.Invoke(new CancelSession());
    }

    private void DisposeVisualResources()
    {
        if (_resourcesDisposed) return;
        _resourcesDisposed = true;
        Loaded -= OnLoaded;
        PreviewKeyDown -= OnPreviewKeyDown;
        PreviewTextInput -= OnPreviewTextInput;
        PreviewMouseUp -= OnPreviewMouseUp;
        PreviewMouseDown -= OnPreviewMouseDown;
        PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
        Deactivated -= OnDeactivated;
        Activated -= OnActivated;
        StopInputSwitcherCheck();
        Closed -= OnClosed;
        Dispatcher.ShutdownStarted -= OnDispatcherShutdownStarted;
        if (_zoom is not null) _zoom.ZoomedChanged -= OnZoomedChanged;
        UnqueueEntranceRipple();
        _controllers.Dispose();
        _visual.Bottom.LayoutTransitions.Dispose();
        _visual.Bottom.TrayTransitions.Dispose();
        _visual.Effects.SceneRipples.Dispose();
    }

    private void OnClosed(object? sender, EventArgs e) => DisposeVisualResources();

    private void OnDispatcherShutdownStarted(object? sender, EventArgs e) => DisposeVisualResources();

    private DoubleAnimation Fade(double from, double to) =>
        new(from, to, ExitFadeDuration) { EasingFunction = EaseOut() };

    private static CubicEase EaseOut() => new() { EasingMode = EasingMode.EaseOut };

    // Reading the locked pixels directly skips the intermediate HBITMAP copy, several times faster per frame.
    private static BitmapSource CreateFrozenFrame(GdiBitmap frame)
    {
        var pixels = frame.LockBits(
            new GdiRectangle(0, 0, frame.Width, frame.Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var source = BitmapSource.Create(
                frame.Width,
                frame.Height,
                96,
                96,
                PixelFormats.Bgra32,
                null,
                pixels.Scan0,
                checked(pixels.Stride * frame.Height),
                pixels.Stride);
            source.Freeze();
            return source;
        }
        finally
        {
            frame.UnlockBits(pixels);
        }
    }

    private SelectionOutcome CreateSelectionCopy(GdiRectangle bounds) =>
        ReferenceEquals(_visual.Selection.Screenshot.Source, _capturedImage)
            ? new(bounds, (GdiBitmap)_frame.Clone())
            : VisibleImage.CreateSelection((BitmapSource)_visual.Selection.Screenshot.Source, bounds);

    private void DisposeUnownedVisualResources()
    {
        _visual.TranslationAction.LoadingIndicator.Dispose();
        _visual.Music.LoadingIndicator.Dispose();
        _visual.Music.Waveform.Dispose();
        _visual.Bottom.LayoutTransitions.Dispose();
        _visual.Bottom.TrayTransitions.Dispose();
        _visual.Effects.SceneRipples.Dispose();
    }

    private static SolidColorBrush CreateFrozenSolidBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Thickness TaskbarInsets(GdiRectangle monitor, GdiRectangle workArea, double scale, bool overscan)
    {
        var edge = overscan ? 1 : 0;
        return new Thickness(
            Math.Max(0, workArea.Left - monitor.Left) / scale + edge,
            Math.Max(0, workArea.Top - monitor.Top) / scale + edge,
            Math.Max(0, monitor.Right - workArea.Right) / scale + edge,
            Math.Max(0, monitor.Bottom - workArea.Bottom) / scale + edge);
    }
}
