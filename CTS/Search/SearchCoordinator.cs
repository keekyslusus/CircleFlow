using CircleToSearch.Ui;

namespace CircleToSearch.Search;

public enum SearchState { Idle, Cancelable, Uploading }

public sealed class SearchCoordinator
{
    internal static readonly TimeSpan HideOwnWindowsTimeout = TimeSpan.FromMilliseconds(500);

    private readonly ISearchSessionWorkflow _workflow;
    private readonly Func<IDisposable> _warmUpGraphics;
    private readonly Func<Task> _hideOwnWindows;
    private readonly Func<SearchSessionOptions> _sessionOptions;
    private readonly IPluginNotifier _notifier;
    private readonly UiStrings _strings;
    private readonly PluginLog _log;
    private readonly TimeProvider _time;
    private readonly object _lifecycleGate = new();
    private int _state;
    private SessionCancellation? _cancellation;
    private Task _activeSession = Task.CompletedTask;
    private Task? _stopTask;
    private TaskCompletionSource? _stopCompletion;
    private bool _stopWorkStarted;
    private bool _stopping;

    internal SearchCoordinator(
        ISearchSessionWorkflow workflow,
        Func<IDisposable> warmUpGraphics,
        Func<Task> hideOwnWindows,
        Func<SearchSessionOptions> sessionOptions,
        IPluginNotifier notifier,
        UiStrings strings,
        PluginLog log,
        TimeProvider? time = null)
    {
        _workflow = workflow;
        _warmUpGraphics = warmUpGraphics;
        _hideOwnWindows = hideOwnWindows;
        _sessionOptions = sessionOptions;
        _notifier = notifier;
        _strings = strings;
        _log = log;
        _time = time ?? TimeProvider.System;
    }

    public SearchState State => (SearchState)Volatile.Read(ref _state);

    public Task StartFromHotkeyAsync()
    {
        try
        {
            lock (_lifecycleGate)
            {
                if (_stopping) return IgnoreTrigger("runtime is stopping");
            }
            return State switch
            {
                SearchState.Cancelable => CancelActiveSession(),
                SearchState.Uploading => IgnoreTrigger("upload in progress"),
                _ => StartSession("hotkey"),
            };
        }
        catch (Exception exception)
        {
            SurfaceFailure("starting the selection failed", _strings.StartingSelectionFailed(exception.Message), exception);
            return Task.CompletedTask;
        }
    }

    public Task OpenAsync()
    {
        try
        {
            lock (_lifecycleGate)
            {
                if (_stopping) return IgnoreTrigger("runtime is stopping");
            }
            return State == SearchState.Idle ? StartSession("open") : IgnoreTrigger("another session is active");
        }
        catch (Exception exception)
        {
            SurfaceFailure("starting the selection failed", _strings.StartingSelectionFailed(exception.Message), exception);
            return Task.CompletedTask;
        }
    }

    public Task CancelActiveSession()
    {
        SessionCancellation? cancellation;
        Task activeSession;
        lock (_lifecycleGate)
        {
            cancellation = _cancellation;
            activeSession = _activeSession;
        }
        try
        {
            _log.Info(nameof(SearchCoordinator), "canceling the active session");
            cancellation?.Cancel();
        }
        catch (Exception exception)
        {
            _log.Error(nameof(SearchCoordinator), "canceling the session failed", exception);
        }
        return activeSession;
    }

    internal void RequestStop()
    {
        lock (_lifecycleGate)
        {
            if (_stopping) return;
            _stopping = true;
            _stopCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _stopTask = _stopCompletion.Task;
        }
    }

    public Task StopAsync()
    {
        SessionCancellation? cancellation;
        TaskCompletionSource completion;
        Task activeSession;
        lock (_lifecycleGate)
        {
            if (!_stopping)
            {
                _stopping = true;
                _stopCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _stopTask = _stopCompletion.Task;
            }
            if (_stopWorkStarted) return _stopTask!;
            _stopWorkStarted = true;
            cancellation = _cancellation;
            activeSession = _activeSession;
            completion = _stopCompletion!;
        }

        _ = FinishStopAsync(activeSession, cancellation, completion);
        return _stopTask!;
    }

    private Task StartSession(string trigger)
    {
        SessionCancellation cancellation;
        SearchSessionOptions options;
        TaskCompletionSource completion;
        lock (_lifecycleGate)
        {
            if (_stopping) return IgnoreTrigger("runtime is stopping");
            if (!_activeSession.IsCompleted) return IgnoreTrigger("session already active");
            options = _sessionOptions();
            cancellation = new SessionCancellation();
            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _cancellation = cancellation;
            _activeSession = completion.Task;
            SetState(SearchState.Cancelable);
        }

        _ = RunSessionAsync(trigger, options, cancellation, completion);
        return completion.Task;
    }

    private async Task RunSessionAsync(
        string trigger,
        SearchSessionOptions options,
        SessionCancellation cancellation,
        TaskCompletionSource completion)
    {
        try
        {
            _log.Info(nameof(SearchCoordinator), $"selection started via {trigger}");
            // Started before the hide delay so that the wait also covers creating the graphics device.
            using var warmup = _warmUpGraphics();
            await HideOwnWindowsAsync(cancellation.Token).ConfigureAwait(false);
            try
            {
                await Task.Delay(options.HideDelayMilliseconds, cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _log.Info(nameof(SearchCoordinator), "session canceled before capture");
                return;
            }

            await _workflow.RunAsync(
                options,
                () => SetState(SearchState.Uploading),
                cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.Info(nameof(SearchCoordinator), "session canceled");
        }
        catch (Exception exception)
        {
            SurfaceFailure("the search failed", _strings.SearchFailed(exception.Message), exception);
        }
        finally
        {
            lock (_lifecycleGate)
            {
                if (ReferenceEquals(_cancellation, cancellation))
                {
                    _cancellation = null;
                    SetState(SearchState.Idle);
                }
            }
            cancellation.Complete();
            completion.TrySetResult();
        }
    }

    private async Task FinishStopAsync(
        Task activeSession,
        SessionCancellation? cancellation,
        TaskCompletionSource completion)
    {
        Exception? stopFailure = null;

        try
        {
            if (cancellation is not null)
                await Task.Run(cancellation.Cancel).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            stopFailure = exception;
        }

        try
        {
            await activeSession.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            stopFailure = stopFailure is null
                ? exception
                : new AggregateException(stopFailure, exception);
        }

        if (stopFailure is not null)
        {
            _log.SafeError(nameof(SearchCoordinator), "stop-active-session", stopFailure);
            completion.TrySetException(stopFailure);
            return;
        }

        completion.TrySetResult();
    }

    private Task IgnoreTrigger(string reason)
    {
        _log.Info(nameof(SearchCoordinator), $"hotkey ignored: {reason}");
        return Task.CompletedTask;
    }

    // Hiding runs on the main UI thread; when that thread is busy, waiting for it would leave the hotkey
    // canceling a session that never shows an overlay.
    private async Task HideOwnWindowsAsync(CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        Task? hiding = null;
        try
        {
            hiding = _hideOwnWindows();
            await hiding.WaitAsync(HideOwnWindowsTimeout, _time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException) when (hiding is not null)
        {
            _log.Warn(nameof(SearchCoordinator),
                $"hiding application windows did not finish within {HideOwnWindowsTimeout.TotalMilliseconds:0} ms; " +
                "capturing without waiting");
            _ = LogLateHidingAsync(hiding, started, reportDuration: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The capture delay that follows sees the same cancellation and reports it.
            if (hiding is not null) _ = LogLateHidingAsync(hiding, started, reportDuration: false);
        }
        catch (Exception exception)
        {
            _log.Warn(nameof(SearchCoordinator), $"hiding application windows failed: {exception.Message}");
        }
    }

    private async Task LogLateHidingAsync(Task hiding, long started, bool reportDuration)
    {
        try { await hiding.ConfigureAwait(false); }
        catch (Exception exception)
        {
            _log.Warn(nameof(SearchCoordinator), $"hiding application windows failed: {exception.Message}");
            return;
        }
        if (!reportDuration) return;
        _log.Warn(nameof(SearchCoordinator),
            $"hiding application windows finished after {_time.GetElapsedTime(started).TotalMilliseconds:0} ms");
    }

    private void SurfaceFailure(string logMessage, string userMessage, Exception exception)
    {
        _log.Error(nameof(SearchCoordinator), logMessage, exception);
        _notifier.ShowError(_strings.PluginTitle, userMessage);
    }

    private void SetState(SearchState state) => Volatile.Write(ref _state, (int)state);

    private sealed class SessionCancellation
    {
        private readonly CancellationTokenSource _source = new();
        private readonly object _gate = new();
        private int _cancelers;
        private bool _completed;

        public CancellationToken Token => _source.Token;

        public void Cancel()
        {
            lock (_gate)
            {
                if (_completed) return;
                _cancelers++;
            }
            try { _source.Cancel(); }
            finally
            {
                lock (_gate)
                {
                    _cancelers--;
                    if (_completed && _cancelers == 0) _source.Dispose();
                }
            }
        }

        public void Complete()
        {
            lock (_gate)
            {
                if (_completed) return;
                _completed = true;
                if (_cancelers == 0) _source.Dispose();
            }
        }
    }
}
