using CircleToSearch.Interop;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class RenewableStaThreadTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly List<QueuedDispatcher> _dispatchers = [];
    private int _replacements;
    private bool _failCreation;

    [Fact]
    public async Task Idle_thread_is_replaced_once_and_the_next_lease_gets_the_new_one()
    {
        var thread = CreateThread();
        thread.TryLease()!.Dispose();

        await RunQueuedReplacementAsync(_dispatchers[0]);

        Assert.Equal(1, _replacements);
        Assert.True(_dispatchers[0].Stopped);
        using var lease = thread.TryLease();
        Assert.Same(_dispatchers[1], lease!.Dispatcher);
        _time.Advance(RenewableStaThread.IdleTimeout * 2);
        Assert.Equal(2, _dispatchers.Count);
    }

    [Fact]
    public async Task Thread_stays_while_any_lease_is_held()
    {
        var thread = CreateThread();
        var window = thread.TryLease()!;
        var show = thread.TryLease()!;
        show.Dispose();
        show.Dispose();
        _time.Advance(RenewableStaThread.IdleTimeout);
        Assert.False(thread.IsIdle);

        window.Dispose();
        await RunQueuedReplacementAsync(_dispatchers[0]);

        Assert.Equal(1, _replacements);
    }

    [Fact]
    public async Task Lease_taken_after_the_replacement_was_queued_keeps_the_thread()
    {
        var thread = CreateThread();
        thread.TryLease()!.Dispose();
        await WaitForQueuedReplacementAsync(_dispatchers[0]);

        using (var lease = thread.TryLease())
        {
            _dispatchers[0].RunPosted();
            Assert.Same(_dispatchers[0], lease!.Dispatcher);
            Assert.False(_dispatchers[0].Stopped);
        }

        await RunQueuedReplacementAsync(_dispatchers[0]);
        Assert.True(_dispatchers[0].Stopped);
    }

    [Fact]
    public async Task Use_restarts_the_idle_wait()
    {
        var thread = CreateThread();
        thread.TryLease()!.Dispose();
        _time.Advance(RenewableStaThread.IdleTimeout / 2);
        thread.TryLease()!.Dispose();
        await WaitForQueuedReplacementAsync(_dispatchers[0], RenewableStaThread.IdleTimeout);

        Assert.Equal(1, _dispatchers[0].Posts);
    }

    [Fact]
    public async Task Failed_replacement_keeps_the_running_thread()
    {
        var thread = CreateThread();
        thread.TryLease()!.Dispose();
        _failCreation = true;

        await RunQueuedReplacementAsync(_dispatchers[0]);

        Assert.Equal(0, _replacements);
        Assert.False(_dispatchers[0].Stopped);
        using var lease = thread.TryLease();
        Assert.Same(_dispatchers[0], lease!.Dispatcher);
    }

    [Fact]
    public async Task Stopped_thread_is_neither_leased_nor_replaced()
    {
        var thread = CreateThread();
        thread.TryLease()!.Dispose();
        await WaitForQueuedReplacementAsync(_dispatchers[0]);

        await thread.StopAsync();
        _dispatchers[0].RunPosted();

        Assert.Null(thread.TryLease());
        Assert.Single(_dispatchers);
    }

    private RenewableStaThread CreateThread() => new(
        () =>
        {
            if (_failCreation) throw new InvalidOperationException("No thread.");
            var dispatcher = new QueuedDispatcher();
            _dispatchers.Add(dispatcher);
            return dispatcher;
        },
        _ => _replacements++,
        new PluginLog(TestOutputPaths.NewTempDirectory(nameof(RenewableStaThreadTests))),
        _time);

    private async Task RunQueuedReplacementAsync(QueuedDispatcher dispatcher)
    {
        await WaitForQueuedReplacementAsync(dispatcher);
        dispatcher.RunPosted();
    }

    private async Task WaitForQueuedReplacementAsync(QueuedDispatcher dispatcher, TimeSpan? idle = null)
    {
        _time.Advance(idle ?? RenewableStaThread.IdleTimeout);
        await dispatcher.Posted.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class QueuedDispatcher : IStaDispatcher
    {
        private TaskCompletionSource<Action> _posted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Posted => _posted.Task;
        public int Posts { get; private set; }
        public bool Stopped { get; private set; }

        public bool TryPost(Action action)
        {
            Posts++;
            _posted.SetResult(action);
            return true;
        }

        public void RunPosted()
        {
            var action = _posted.Task.Result;
            _posted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            action();
        }

        public void Send(Action action) => action();

        public Task StopAsync()
        {
            Stopped = true;
            return Task.CompletedTask;
        }

        public void Dispose() => Stopped = true;
    }
}
