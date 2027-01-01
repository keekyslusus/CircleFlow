namespace CircleToSearch.Interop;

// A thread that rendered keeps WPF's graphics device and the driver's buffers, over 100 MB, after its windows
// close. Ending the thread frees the most.
// Once every lease has been returned for a while, the thread is replaced by one that has not rendered yet,
// so the memory is freed while idle and the next user still finds a running thread.
internal sealed class RenewableStaThread
{
    internal static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

    private readonly Func<IStaDispatcher> _createDispatcher;
    private readonly Action<Task> _replaced;
    private readonly TimeProvider _time;
    private readonly PluginLog _log;
    private readonly object _gate = new();
    private IStaDispatcher _dispatcher;
    private int _leases;
    private int _idleGeneration;
    private Task? _stopTask;

    // replaced gets the exit of the old thread. It runs on that thread before anyone can lease the new one,
    // so it can clear state that belongs to the thread.
    public RenewableStaThread(
        Func<IStaDispatcher> createDispatcher,
        Action<Task> replaced,
        PluginLog log,
        TimeProvider? time = null)
    {
        _createDispatcher = createDispatcher;
        _replaced = replaced;
        _log = log;
        _time = time ?? TimeProvider.System;
        _dispatcher = createDispatcher();
    }

    public bool IsIdle
    {
        get { lock (_gate) return _leases == 0; }
    }

    // The thread is not replaced while a lease is held. Returns null once stopped.
    public Lease? TryLease()
    {
        lock (_gate)
        {
            if (_stopTask is not null) return null;
            _leases++;
            return new Lease(this, _dispatcher);
        }
    }

    public Task StopAsync()
    {
        lock (_gate) return _stopTask ??= _dispatcher.StopAsync();
    }

    private void Return()
    {
        int generation;
        lock (_gate)
        {
            if (--_leases != 0 || _stopTask is not null) return;
            generation = ++_idleGeneration;
        }
        _ = ReplaceWhenIdleAsync(generation);
    }

    private async Task ReplaceWhenIdleAsync(int generation)
    {
        await Task.Delay(IdleTimeout, _time).ConfigureAwait(false);
        IStaDispatcher dispatcher;
        lock (_gate)
        {
            if (!IsIdleSince(generation)) return;
            dispatcher = _dispatcher;
        }
        dispatcher.TryPost(() => Replace(generation));
    }

    private void Replace(int generation)
    {
        lock (_gate)
        {
            if (!IsIdleSince(generation)) return;
            IStaDispatcher replacement;
            try { replacement = _createDispatcher(); }
            catch (Exception exception)
            {
                _log.SafeError(nameof(RenewableStaThread), "start-replacement-thread", exception);
                return;
            }
            var retired = _dispatcher;
            _dispatcher = replacement;
            _replaced(retired.StopAsync());
            _log.Info(nameof(RenewableStaThread), $"idle thread '{Thread.CurrentThread.Name}' replaced");
        }
    }

    private bool IsIdleSince(int generation) =>
        _leases == 0 && _idleGeneration == generation && _stopTask is null;

    internal sealed class Lease(RenewableStaThread owner, IStaDispatcher dispatcher) : IDisposable
    {
        private int _returned;

        public IStaDispatcher Dispatcher { get; } = dispatcher;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _returned, 1) == 0) owner.Return();
        }
    }
}
