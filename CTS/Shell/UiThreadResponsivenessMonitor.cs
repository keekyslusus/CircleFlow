namespace CircleToSearch.Shell;

// A busy main UI thread stalls everything queued to it without an exception; only the delay before it runs
// a queued probe shows when it stopped responding and for how long.
internal sealed class UiThreadResponsivenessMonitor : IDisposable
{
    internal static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan StallThreshold = TimeSpan.FromSeconds(3);

    private readonly Action<Action> _postToUiThread;
    private readonly TimeProvider _time;
    private readonly PluginLog _log;
    private readonly object _gate = new();
    private ITimer? _timer;
    private long? _pendingSince;
    private bool _stallReported;
    private bool _disposed;

    public UiThreadResponsivenessMonitor(Action<Action> postToUiThread, TimeProvider time, PluginLog log)
    {
        _postToUiThread = postToUiThread;
        _time = time;
        _log = log;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null) return;
            _timer = _time.CreateTimer(_ => Probe(), null, ProbeInterval, ProbeInterval);
        }
    }

    public void Dispose()
    {
        ITimer? timer;
        lock (_gate)
        {
            _disposed = true;
            timer = _timer;
            _timer = null;
        }
        timer?.Dispose();
    }

    internal void Probe()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_pendingSince is { } since)
            {
                var waited = _time.GetElapsedTime(since);
                if (_stallReported || waited < StallThreshold) return;
                _stallReported = true;
                _log.Warn(nameof(UiThreadResponsivenessMonitor),
                    $"main UI thread has not responded for {waited.TotalMilliseconds:0} ms");
                return;
            }
            _pendingSince = _time.GetTimestamp();
        }

        try { _postToUiThread(OnUiThreadResponded); }
        catch (Exception exception)
        {
            lock (_gate) _pendingSince = null;
            _log.SafeError(nameof(UiThreadResponsivenessMonitor), "post-ui-thread-probe", exception);
        }
    }

    private void OnUiThreadResponded()
    {
        TimeSpan waited;
        bool stallReported;
        lock (_gate)
        {
            if (_pendingSince is not { } since) return;
            waited = _time.GetElapsedTime(since);
            stallReported = _stallReported;
            _pendingSince = null;
            _stallReported = false;
        }
        if (stallReported)
            _log.Warn(nameof(UiThreadResponsivenessMonitor),
                $"main UI thread responded again after {waited.TotalMilliseconds:0} ms");
        else if (waited >= StallThreshold)
            _log.Warn(nameof(UiThreadResponsivenessMonitor),
                $"main UI thread responded after {waited.TotalMilliseconds:0} ms");
    }
}
