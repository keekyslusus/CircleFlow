using System.Windows.Threading;
using CircleToSearch.Interop;
using GdiBitmap = System.Drawing.Bitmap;

namespace CircleToSearch.Capture;

public sealed class OverlaySessionFactory : IOverlaySessionFactory, IDisposable, IAsyncDisposable
{
    private static readonly TimeSpan ReclaimDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly PluginLog _log;
    private readonly IPointerMonitorCapture _capture;
    private readonly IOverlayWindowFactory _windowFactory;
    private readonly IStaDispatcher _dispatcher;
    private readonly object _gate = new();
    private readonly List<TaskCompletionSource<IOverlaySession?>> _pendingOpens = [];
    private readonly List<ActiveOverlay> _activeSessions = [];
    private Dispatcher? _uiDispatcher;
    private IntPtr _previousDpiContext;
    private int _runningSessions;
    private int _reclaimGeneration;
    private int _disposed;
    private Task? _stopTask;

    internal OverlaySessionFactory(
        PluginLog log,
        IPointerMonitorCapture capture,
        IOverlayWindowFactory windowFactory,
        IStaDispatcher dispatcher)
    {
        _log = log;
        _capture = capture;
        _windowFactory = windowFactory;
        _dispatcher = dispatcher;
    }

    public Task<IOverlaySession?> OpenAsync(OverlayLaunchOptions options, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0 || cancellationToken.IsCancellationRequested)
            return Task.FromResult<IOverlaySession?>(null);

        var ready = new TaskCompletionSource<IOverlaySession?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return Task.FromResult<IOverlaySession?>(null);
            _pendingOpens.Add(ready);
        }

        if (!_dispatcher.TryPost(() => OpenOnDispatcher(options, cancellationToken, ready)))
            CompletePendingOpen(ready, null);

        return ready.Task;
    }

    public void Dispose()
    {
        try { StopAsync().WaitAsync(ShutdownTimeout).GetAwaiter().GetResult(); }
        catch (TimeoutException) { }
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    public Task StopAsync()
    {
        lock (_gate)
        {
            if (_stopTask is not null) return _stopTask;
            Interlocked.Exchange(ref _disposed, 1);
            _stopTask = StopCoreAsync();
            return _stopTask;
        }
    }

    private async Task StopCoreAsync()
    {
        await _dispatcher.StopAsync().ConfigureAwait(false);
        List<TaskCompletionSource<IOverlaySession?>> pending;
        lock (_gate)
        {
            pending = [.. _pendingOpens];
            _pendingOpens.Clear();
        }
        foreach (var open in pending)
            open.TrySetResult(null);
    }

    private void OpenOnDispatcher(
        OverlayLaunchOptions options,
        CancellationToken cancellationToken,
        TaskCompletionSource<IOverlaySession?> ready)
    {
        if (Volatile.Read(ref _disposed) != 0 || cancellationToken.IsCancellationRequested)
        {
            CompletePendingOpen(ready, null);
            return;
        }

        EnsureDispatcherInitialized();
        OverlaySession? session = null;
        OverlayWindow? window = null;
        PointerMonitorCaptureResult? capture = null;
        OverlayFramePaceProbe? probe = null;
        CancellationTokenRegistration registration = default;
        ActiveOverlay? active = null;
        try
        {
            capture = _capture.Capture();
            if (capture is null)
            {
                _log.Warn(nameof(OverlaySessionFactory), "capturing the pointer monitor failed; selection canceled");
                CompletePendingOpen(ready, null);
                return;
            }

            if (Volatile.Read(ref _disposed) != 0 || cancellationToken.IsCancellationRequested)
            {
                capture.Frame.Dispose();
                CompletePendingOpen(ready, null);
                return;
            }

            session = new OverlaySession(_log);
            window = _windowFactory.Create(
                capture.Frame,
                capture.Monitor,
                capture.WorkArea,
                capture.Scale,
                options,
                session.Publish,
                capture.Pointer);
            window.ShutdownDispatcherOnClose = false;
            session.Attach(window);
            probe = OverlayFramePaceProbe.StartOnCurrentThread(_log);
            registration = cancellationToken.Register(() => session.Publish(new CancelSession()));

            active = new ActiveOverlay(session, window, capture.Frame, probe, registration);
            active.OnClosed = (_, _) => CompleteActive(active, failure: null, closeWindow: false);
            window.Closed += active.OnClosed;
            _activeSessions.Add(active);
            Interlocked.Increment(ref _runningSessions);

            window.Show();
            CompletePendingOpen(ready, session);
        }
        catch (Exception exception)
        {
            _log.Error(nameof(OverlaySessionFactory), "overlay session failed to open", exception);
            if (active is not null)
            {
                CompleteActive(active, exception, closeWindow: true);
            }
            else
            {
                probe?.Finish();
                registration.Unregister();
                if (window is not null)
                {
                    try { window.ReleaseVisualTree(); }
                    catch (Exception cleanupFailure)
                    {
                        _log.SafeError(nameof(OverlaySessionFactory), "release-failed-overlay", cleanupFailure);
                    }
                }
                if (capture is not null && window?.FrameTransferred != true)
                    capture.Frame.Dispose();
                session?.Complete(exception);
            }
            FailPendingOpen(ready, exception);
        }
    }

    private void EnsureDispatcherInitialized()
    {
        if (_uiDispatcher is not null) return;
        var dispatcher = Dispatcher.CurrentDispatcher;
        _previousDpiContext = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.DpiAwarenessPerMonitorV2);
        dispatcher.UnhandledException += OnDispatcherUnhandledException;
        dispatcher.ShutdownStarted += OnDispatcherShutdownStarted;
        _uiDispatcher = dispatcher;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Keep the persistent STA dispatcher alive so future overlays do not die with a single failed session.
        e.Handled = true;
        _log.Error(nameof(OverlaySessionFactory), "overlay session failed", e.Exception);
        var active = _activeSessions.ToArray();
        foreach (var item in active)
            CompleteActive(item, e.Exception, closeWindow: true);
    }

    private void OnDispatcherShutdownStarted(object? sender, EventArgs e)
    {
        var active = _activeSessions.ToArray();
        foreach (var item in active)
            CompleteActive(item, failure: null, closeWindow: false);

        if (_uiDispatcher is { } dispatcher)
        {
            dispatcher.UnhandledException -= OnDispatcherUnhandledException;
            dispatcher.ShutdownStarted -= OnDispatcherShutdownStarted;
            _uiDispatcher = null;
        }

        if (_previousDpiContext != IntPtr.Zero)
        {
            NativeMethods.SetThreadDpiAwarenessContext(_previousDpiContext);
            _previousDpiContext = IntPtr.Zero;
        }
    }

    private void CompleteActive(ActiveOverlay active, Exception? failure, bool closeWindow)
    {
        if (active.Completed) return;
        active.Completed = true;
        _activeSessions.Remove(active);

        if (active.OnClosed is not null)
        {
            active.Window.Closed -= active.OnClosed;
            active.OnClosed = null;
        }

        active.Probe.Finish();
        active.Registration.Unregister();

        try { active.Window.ReleaseVisualTree(); }
        catch (Exception releaseFailure)
        {
            _log.SafeError(nameof(OverlaySessionFactory), "release-overlay-visual-tree", releaseFailure);
        }

        if (closeWindow &&
            !active.Window.Dispatcher.HasShutdownStarted &&
            !active.Window.Dispatcher.HasShutdownFinished)
        {
            try { active.Window.Close(); }
            catch (Exception closeFailure)
            {
                _log.SafeError(nameof(OverlaySessionFactory), "close-overlay-window", closeFailure);
            }
        }

        if (!active.Window.FrameTransferred)
            active.Frame.Dispose();

        active.Session.Complete(failure);
        Interlocked.Decrement(ref _runningSessions);
        _log.Info(nameof(OverlaySessionFactory), "overlay session stopped");
        var generation = Interlocked.Increment(ref _reclaimGeneration);
        _ = ReclaimClosedOverlayMemoryAsync(generation);
    }

    private void CompletePendingOpen(TaskCompletionSource<IOverlaySession?> ready, IOverlaySession? session)
    {
        lock (_gate) _pendingOpens.Remove(ready);
        ready.TrySetResult(session);
    }

    private void FailPendingOpen(TaskCompletionSource<IOverlaySession?> ready, Exception exception)
    {
        lock (_gate) _pendingOpens.Remove(ready);
        ready.TrySetException(exception);
    }

    // The closed overlay's screen-sized native bitmaps and render resources are freed only by finalizers,
    // and the small managed heap rarely triggers a full collection on its own.
    private async Task ReclaimClosedOverlayMemoryAsync(int generation)
    {
        // A blocking collection would stutter an overlay reopened right away; that session reclaims when it closes.
        await Task.Delay(ReclaimDelay).ConfigureAwait(false);
        if (Volatile.Read(ref _reclaimGeneration) != generation ||
            Volatile.Read(ref _runningSessions) != 0 ||
            Volatile.Read(ref _disposed) != 0)
            return;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private sealed class ActiveOverlay(
        OverlaySession session,
        OverlayWindow window,
        GdiBitmap frame,
        OverlayFramePaceProbe probe,
        CancellationTokenRegistration registration)
    {
        public OverlaySession Session { get; } = session;
        public OverlayWindow Window { get; } = window;
        public GdiBitmap Frame { get; } = frame;
        public OverlayFramePaceProbe Probe { get; } = probe;
        public CancellationTokenRegistration Registration { get; } = registration;
        public EventHandler? OnClosed { get; set; }
        public bool Completed { get; set; }
    }
}
