using CircleToSearch.Search;
using CircleToSearch.Settings;
using CircleToSearch.Ui;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class SearchCoordinatorTests
{
    [Fact]
    public async Task Capture_waits_for_asynchronous_shell_hiding()
    {
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(hideOwnWindows: () => hidden.Task, time: new FakeTimeProvider());
        var session = harness.Coordinator.OpenAsync();
        Assert.Equal(0, harness.Workflow.Calls);
        Assert.False(session.IsCompleted);
        hidden.SetResult();
        await session.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, harness.Workflow.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Graphics_warm_up_lasts_until_the_session_ends(bool canceledBeforeCapture)
    {
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(hideOwnWindows: () => hidden.Task, time: new FakeTimeProvider());
        var session = harness.Coordinator.OpenAsync();
        Assert.Equal(1, harness.WarmupsStarted);
        Assert.Equal(0, harness.Warmup.DisposeCalls);
        int? disposedAtCapture = null;
        harness.Workflow.Started = () => disposedAtCapture = harness.Warmup.DisposeCalls;
        if (canceledBeforeCapture) _ = harness.Coordinator.CancelActiveSession();
        else hidden.SetResult();
        await session.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(canceledBeforeCapture ? null : 0, disposedAtCapture);
        Assert.Equal(1, harness.Warmup.DisposeCalls);
    }

    [Fact]
    public async Task Capture_proceeds_when_shell_hiding_outlasts_its_timeout()
    {
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var time = new FakeTimeProvider();
        var harness = new Harness(hideOwnWindows: () => hidden.Task, time: time);

        var session = harness.Coordinator.OpenAsync();
        Assert.Equal(0, harness.Workflow.Calls);
        time.Advance(SearchCoordinator.HideOwnWindowsTimeout);
        await session.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, harness.Workflow.Calls);
        Assert.Contains("[WARN] SearchCoordinator hiding application windows did not finish within 500 ms", harness.Log());

        time.Advance(TimeSpan.FromSeconds(2));
        hidden.SetResult();
        Assert.True(SpinWait.SpinUntil(
            () => harness.Log().Contains("hiding application windows finished after 2500 ms"),
            TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Hotkey_cancels_a_session_still_waiting_for_shell_hiding()
    {
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(hideOwnWindows: () => hidden.Task, time: new FakeTimeProvider());

        var session = harness.Coordinator.StartFromHotkeyAsync();
        await harness.Coordinator.StartFromHotkeyAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, harness.Workflow.Calls);
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
        Assert.Contains("session canceled before capture", harness.Log());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Idle_trigger_runs_the_workflow_and_returns_to_idle(bool hotkey)
    {
        var harness = new Harness();

        if (hotkey) await harness.Coordinator.StartFromHotkeyAsync();
        else await harness.Coordinator.OpenAsync();

        Assert.Equal(1, harness.Workflow.Calls);
        Assert.Equal(1, harness.Hidden);
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
    }

    [Fact]
    public async Task Repeated_hotkey_during_cancelable_session_cancels_the_active_session()
    {
        var harness = new Harness();
        harness.Workflow.BlockUntilCanceled = true;

        var session = harness.Coordinator.StartFromHotkeyAsync();
        Assert.True(WaitForState(harness.Coordinator, SearchState.Cancelable));

        await harness.Coordinator.StartFromHotkeyAsync();
        await session;

        Assert.Equal(1, harness.Workflow.Calls);
        Assert.True(harness.Workflow.CancellationObserved);
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
    }

    [Fact]
    public async Task Hotkey_during_upload_is_ignored_without_canceling_the_workflow()
    {
        var harness = new Harness();
        harness.Workflow.StartUploadBeforeBlocking = true;
        harness.Workflow.Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var session = harness.Coordinator.StartFromHotkeyAsync();
        Assert.True(WaitForState(harness.Coordinator, SearchState.Uploading));

        await harness.Coordinator.StartFromHotkeyAsync();
        Assert.False(harness.Workflow.CancellationObserved);
        harness.Workflow.Completion.SetResult();
        await session;

        Assert.Equal(1, harness.Workflow.Calls);
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
    }

    [Theory]
    [InlineData(false, SearchState.Cancelable)]
    [InlineData(true, SearchState.Uploading)]
    public async Task Open_during_an_active_session_is_ignored(
        bool uploadStarted,
        SearchState expectedState)
    {
        var harness = new Harness();
        harness.Workflow.StartUploadBeforeBlocking = uploadStarted;
        harness.Workflow.Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var session = harness.Coordinator.StartFromHotkeyAsync();
        Assert.True(WaitForState(harness.Coordinator, expectedState));

        await harness.Coordinator.OpenAsync();
        harness.Workflow.Completion.SetResult();
        await session;

        Assert.Equal(1, harness.Workflow.Calls);
        Assert.False(harness.Workflow.CancellationObserved);
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
    }

    [Fact]
    public async Task Cancel_while_idle_is_a_noop()
    {
        var harness = new Harness();

        await harness.Coordinator.CancelActiveSession();

        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
        Assert.Equal(0, harness.Workflow.Calls);
    }

    [Fact]
    public async Task Workflow_exception_surfaces_one_failure_and_returns_to_idle()
    {
        var harness = new Harness();
        harness.Workflow.Exception = new InvalidOperationException("workflow exploded");

        await harness.Coordinator.StartFromHotkeyAsync();

        Assert.Contains("workflow exploded", Assert.Single(harness.Notifier.Errors));
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
    }

    [Fact]
    public async Task Cancellation_does_not_surface_a_failure()
    {
        var harness = new Harness();
        harness.Workflow.BlockUntilCanceled = true;

        var session = harness.Coordinator.StartFromHotkeyAsync();
        Assert.True(WaitForState(harness.Coordinator, SearchState.Cancelable));
        await harness.Coordinator.CancelActiveSession();
        await session;

        Assert.Empty(harness.Notifier.Errors);
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
    }

    [Fact]
    public async Task Hide_failure_is_suppressed_and_workflow_still_runs()
    {
        var harness = new Harness(hideMainWindow: () => throw new InvalidOperationException("host unavailable"));

        await harness.Coordinator.StartFromHotkeyAsync();

        Assert.Equal(1, harness.Workflow.Calls);
        Assert.Empty(harness.Notifier.Errors);
    }

    [Fact]
    public async Task A_new_session_can_start_after_the_previous_one_finishes()
    {
        var harness = new Harness();

        await harness.Coordinator.StartFromHotkeyAsync();
        await harness.Coordinator.StartFromHotkeyAsync();

        Assert.Equal(2, harness.Workflow.Calls);
    }

    [Fact]
    public async Task Hide_delay_observes_session_cancellation()
    {
        var harness = new Harness(hideDelayMilliseconds: 30_000);

        var session = harness.Coordinator.StartFromHotkeyAsync();
        Assert.True(WaitForState(harness.Coordinator, SearchState.Cancelable));
        await harness.Coordinator.StartFromHotkeyAsync();
        await session;

        Assert.Equal(0, harness.Workflow.Calls);
        Assert.Equal(SearchState.Idle, harness.Coordinator.State);
    }

    [Fact]
    public async Task Stop_is_idempotent_and_permanently_rejects_new_sessions()
    {
        var harness = new Harness();

        var first = harness.Coordinator.StopAsync();
        var second = harness.Coordinator.StopAsync();
        await first;
        await harness.Coordinator.StartFromHotkeyAsync();
        await harness.Coordinator.OpenAsync();

        Assert.Same(first, second);
        Assert.Equal(0, harness.Workflow.Calls);
        Assert.Equal(0, harness.Hidden);
    }

    [Fact]
    public async Task Stop_cancels_and_waits_for_the_published_active_session()
    {
        var harness = new Harness();
        harness.Workflow.BlockUntilCanceled = true;
        var session = harness.Coordinator.OpenAsync();
        Assert.True(WaitForState(harness.Coordinator, SearchState.Cancelable));

        var stop = harness.Coordinator.StopAsync();

        await stop.WaitAsync(TimeSpan.FromSeconds(2));
        await session;
        Assert.True(harness.Workflow.CancellationObserved);
        await harness.Coordinator.OpenAsync();
        Assert.Equal(1, harness.Workflow.Calls);
    }

    [Fact]
    public async Task Stop_waits_for_the_active_session_when_a_cancellation_callback_throws()
    {
        var harness = new Harness();
        harness.Workflow.Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Workflow.CompleteOnCancellation = false;
        harness.Workflow.CancellationCallbackException = new InvalidOperationException("cancel failed");
        var session = harness.Coordinator.OpenAsync();
        Assert.True(WaitForState(harness.Coordinator, SearchState.Cancelable));

        var stop = harness.Coordinator.StopAsync();

        Assert.True(SpinWait.SpinUntil(
            () => harness.Workflow.CancellationObserved,
            TimeSpan.FromSeconds(2)));
        Assert.False(stop.IsCompleted);

        harness.Workflow.Completion.SetResult();
        await session;
        await Assert.ThrowsAnyAsync<Exception>(() => stop);
    }

    private static bool WaitForState(SearchCoordinator coordinator, SearchState state) =>
        SpinWait.SpinUntil(() => coordinator.State == state, TimeSpan.FromSeconds(5));

    private sealed class Harness
    {
        private readonly string _logDirectory;

        public Harness(
            Action? hideMainWindow = null,
            int hideDelayMilliseconds = 0,
            Func<Task>? hideOwnWindows = null,
            TimeProvider? time = null)
        {
            var logDirectory = Path.Combine(
                TestOutputPaths.TempDirectory,
                "CircleToSearch.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(logDirectory);
            _logDirectory = logDirectory;
            var settings = new AppSettings { HideDelayMilliseconds = hideDelayMilliseconds };
            Workflow = new FakeWorkflow();
            Notifier = new FakeNotifier();
            Coordinator = new SearchCoordinator(
                Workflow,
                () => { WarmupsStarted++; return Warmup; },
                hideOwnWindows ?? (() => { if (hideMainWindow is null) Hidden++; else hideMainWindow(); return Task.CompletedTask; }),
                () => new SearchSessionOptions(HideDelayMilliseconds: settings.HideDelayMilliseconds),
                Notifier,
                TestUiStrings.English,
                new PluginLog(logDirectory),
                time);
        }

        public SearchCoordinator Coordinator { get; }
        public FakeWorkflow Workflow { get; }
        public TestOverlayWarmup Warmup { get; } = new();
        public int WarmupsStarted { get; private set; }
        public FakeNotifier Notifier { get; }
        public int Hidden { get; private set; }

        public string Log()
        {
            var path = Path.Combine(_logDirectory, "plugin.log");
            if (!File.Exists(path)) return "";
            // PluginLog drops a line it cannot open for appending, so polling must leave writers room.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }

    private sealed class FakeWorkflow : ISearchSessionWorkflow
    {
        public int Calls { get; private set; }
        public Action? Started { get; set; }
        public bool BlockUntilCanceled { get; set; }
        public bool CancellationObserved { get; private set; }
        public bool StartUploadBeforeBlocking { get; set; }
        public bool CompleteOnCancellation { get; set; } = true;
        public TaskCompletionSource? Completion { get; set; }
        public Exception? CancellationCallbackException { get; set; }
        public Exception? Exception { get; set; }

        public async Task RunAsync(SearchSessionOptions options, Action onUploadStarted, CancellationToken cancellationToken)
        {
            Calls++;
            Started?.Invoke();
            if (Exception is not null) throw Exception;
            if (StartUploadBeforeBlocking) onUploadStarted();
            if (BlockUntilCanceled)
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
                catch (OperationCanceledException)
                {
                    CancellationObserved = true;
                    throw;
                }
            }
            if (Completion is not null)
            {
                using var registration = cancellationToken.Register(() =>
                {
                    CancellationObserved = true;
                    if (CompleteOnCancellation)
                        Completion.TrySetCanceled(cancellationToken);
                    if (CancellationCallbackException is not null)
                        throw CancellationCallbackException;
                });
                await Completion.Task;
            }
        }
    }

    private sealed class FakeNotifier : IPluginNotifier
    {
        public List<string> Errors { get; } = [];
        public void ShowMessage(string title, string message) { }
        public void ShowMessageWithButton(string title, string message, string button, Action action, NotificationLink? link = null) { }
        public void ShowError(string title, string message) => Errors.Add(message);
    }
}
