using System.Windows;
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
    private readonly OverlayModeCoordinator _modes;
    private readonly OverlayInputRouter _input;
    private readonly KeyboardLanguageSnapshot _initialInputLanguage;
    private bool _cancelPublished;
    private bool _exitFadeStarted;
    private bool _entranceRipplePending;
    private bool _resourcesDisposed;
    private bool _shutdownFinished;
    private DispatcherTimer? _inputSwitcherCheck;

    internal OverlayInteractionMode Mode => _interaction.Mode;

    internal bool FrameTransferred { get; private set; }

    internal bool ShutdownDispatcherOnClose { get; set; } = true;

    internal OverlayVisual VisualState => _visual;

    internal OverlayControllers Controllers => _controllers;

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
        SearchSessionOptions? sessionOptions = null)
    {
        var session = (sessionOptions ?? new SearchSessionOptions()) with
        {
            PaddingPx = options.PaddingPx,
            LassoMinDiagonalPx = options.MinDiagonalPx,
        };
        _frame = frame;
        _exitFade = exitFade;
        _clickThroughOnCancel = clickThroughOnCancel;
        _publishCommand = publishCommand;
        _strings = strings;
        _initialInputLanguage = session.InputLanguage;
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
                session,
                () => CancelInternal(),
                OnSelectionDrawn));
        }
        catch
        {
            DisposeUnownedVisualResources();
            Content = null;
            throw;
        }
        _modes = new OverlayModeCoordinator(
            _interaction,
            _controllers,
            _visual.Bottom,
            cursor => Cursor = cursor,
            RestoreSelectionChrome,
            FadeToDesktop,
            () => _fadeScreenshotAfterUnzoom = false);
        _input = new OverlayInputRouter(
            _controllers,
            _visual,
            _modes,
            this,
            cursor => Cursor = cursor,
            OnSelectionStarted,
            RestoreSelectionChrome,
            () => CancelInternal(),
            _publishCommand is not null);
        if (_controllers.Zoom is { } zoom) zoom.ZoomedChanged += OnZoomedChanged;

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
            options.SessionOptions)
    {
    }

    public void CancelFromCoordinator() => Dispatcher.BeginInvoke(new Action(() => CancelInternal()));

    internal void SetDebugPanelOpen(bool open) => _modes.SetDebugPanelOpen(open);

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

    internal void ReportAudio(MusicVisualizationFrame frame) => _controllers.Music.ReportAudio(frame);

    internal void ShowWidgetResult(VisualSearchPreparationOutcome outcome)
        => _controllers.Widget.ShowResult(outcome);

    internal void ShowMusicResult(MusicRecognitionOutcome outcome)
    {
        if (_interaction.IsFinished || Mode != OverlayInteractionMode.Listening ||
            outcome.Status == MusicRecognitionStatus.Canceled) return;
        ApplyModeTransition(OverlayInteractionMode.MusicResult);
        _controllers.Music.ShowResult(outcome);
    }

    internal bool IsActionTrayInteraction(object? originalSource, Point windowPoint) =>
        IsOverlayChromeInteraction(originalSource, windowPoint);

    internal void ShowTranslation(ScreenTranslationResult result) => _controllers.Translation.ShowResult(result);

    internal void ShowTranslationFailure(Guid requestId, TranslationFailure failure) =>
        _controllers.Translation.ShowFailure(requestId, failure);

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
        _controllers.ActionTray.ShowEntrance();
        _controllers.QrCodes.Start();
        QueueEntranceRipple();
        _controllers.InputLanguage.Attach(this, _initialInputLanguage);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e) => _input.HandlePreviewKeyDown(e);

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e) => _input.HandlePreviewTextInput(e);

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e) => _input.OnPreviewMouseDown();

    internal bool TryHandleShortcut(Key key, ModifierKeys modifiers) => _input.TryHandleShortcut(key, modifiers);

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e) => _input.HandlePreviewMouseUp(e);

    private bool CanStartSelection(object? originalSource, Point point)
    {
        var actionInteraction = IsOverlayChromeInteraction(originalSource, point);
        if (_controllers?.Provider is { IsOpen: true } provider && !actionInteraction)
        {
            provider.SetOpen(false);
            return false;
        }
        return CanAcceptPointerInput() && !actionInteraction;
    }

    private bool CanAcceptPointerInput() => _modes?.CanAcceptPointerInput() ?? _interaction.CanAcceptSelectionInput;

    private void OnSelectionStarted()
    {
        _controllers.ImageSelection.Dismiss();
        _controllers.TextSelection.Dismiss();
        if (Mode == OverlayInteractionMode.TranslationShown)
        {
            _controllers.Translation.CommitVisibleImage();
            ApplyModeTransition(OverlayInteractionMode.Selecting);
        }
        HideSelectionChrome();
    }

    private void OnSelectionDrawn()
    {
        if (!_controllers.Pointer.IsActionSelection)
            _publishCommand?.Invoke(new VisualSelectionStarted(_controllers.Provider.SelectedProviderId));
    }

    private void OnSelectionCompleted(GdiRectangle bounds)
    {
        if (_interaction.IsFinished) return;
        if (_controllers.Pointer.IsActionSelection && _controllers.Pointer.ActiveGesture == ActivePointerGesture.Lasso)
        {
            _controllers.ImageSelection.Select(bounds);
            return;
        }
        if (_controllers.Widget.TryStart(_controllers.Provider.SelectedProviderId, bounds)) return;
        var waitForSelectionHold = _controllers.Pointer.ActiveGesture == ActivePointerGesture.Lasso;
        var usesCapturedImage = ReferenceEquals(_visual.Selection.Screenshot.Source, _capturedImage);
        var selection = usesCapturedImage ? new SelectionOutcome(bounds, _frame) : CreateSelectionCopy(bounds);
        FrameTransferred = usesCapturedImage;
        ApplyModeTransition(OverlayInteractionMode.Closing);
        if (_publishCommand is null) Outcome = OverlayOutcome.VisualSelection(selection);
        else
        {
            try { _publishCommand(new VisualSelection(selection, _controllers.Provider.SelectedProviderId)); }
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

    internal void OnSelectionHoldCompleted()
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
        _controllers.ActionTray.BeginExit();
        _controllers.Selection.BeginSelectionExitFade(SelectionExitFadeDuration, FinishShutdown);
    }

    // The screenshot fades out to the live desktop, which is never zoomed, so the dim and its cutout left over it
    // glide back to where they belong on that desktop. While zooming out, keep the screenshot opaque so the 1x live
    // desktop does not ghost through the magnified screenshot; fade it once the unzoom aligns with the desktop.
    private void FadeToDesktop()
    {
        var waitForUnzoom = _controllers.Zoom is { IsZoomed: true };
        if (waitForUnzoom) _controllers.Zoom!.Unzoom();
        _fadeScreenshotAfterUnzoom = waitForUnzoom;
        _controllers.Selection.FadeSelectionVisuals(fadeScreenshot: !waitForUnzoom);
    }

    private void OnZoomedChanged(bool zoomed)
    {
        if (zoomed || !_fadeScreenshotAfterUnzoom) return;
        _fadeScreenshotAfterUnzoom = false;
        if (Mode is OverlayInteractionMode.WidgetLoading or OverlayInteractionMode.WidgetResult or OverlayInteractionMode.Listening)
            _controllers.Selection.FadeScreenshotToDesktop();
    }

    private void OnSelectionRejected()
    {
        if (_interaction.IsFinished || Mode != OverlayInteractionMode.Selecting) return;
        if (_controllers.ImageSelection.Bounds is null && !_controllers.ImageSelection.IsBareQuestion)
            RestoreSelectionChrome();
        _controllers.Toast.Show(new ToastNotification(_strings.SelectionTooSmall, ToastTone.Error));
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

    private void ApplyModeTransition(OverlayInteractionMode target) => _modes?.TransitionTo(target);

    private void HideSelectionChrome()
    {
        _controllers.ActionTray.HideForSelection();
        _controllers.QrCodes.SetSuppressed(true);
    }

    private void RestoreSelectionChrome()
    {
        _controllers.ActionTray.Restore();
        _controllers.QrCodes.SetSuppressed(false);
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _input.HandlePreviewMouseLeftButtonDown(e, IsOverlayChromeInteraction(e.OriginalSource, e.GetPosition(this)));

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
                _controllers.ActionTray.BeginExit();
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
        if (_controllers.Zoom is { } zoom) zoom.ZoomedChanged -= OnZoomedChanged;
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
