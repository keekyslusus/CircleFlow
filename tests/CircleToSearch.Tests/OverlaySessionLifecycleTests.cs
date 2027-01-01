using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CircleToSearch.Capture;
using CircleToSearch.Capture.OverlayInteractions;
using CircleToSearch.Interop;
using CircleToSearch.Search;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace CircleToSearch.Tests;

[Trait("Category", "Slow")]
public sealed class OverlaySessionLifecycleTests
{
    private static readonly SearchProviderDescriptor[] Providers =
    [
        new(SearchProviderIds.GoogleLens, "Google Lens"),
        new(SearchProviderIds.YandexImages, "Yandex Images"),
    ];

    [Fact]
    public async Task Dispatcher_crash_faults_channel_and_dispose_does_not_wait_for_dead_thread()
    {
        var directory = Path.Combine(TestOutputPaths.TempDirectory, "CircleToSearch.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var ready = new TaskCompletionSource<OverlaySession>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunCrashingOverlay(directory, ready, stopped))
        {
            IsBackground = true,
            Name = "crashing overlay test",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        var session = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var closed = await Assert.ThrowsAsync<ChannelClosedException>(
            () => session.ReadCommandAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));

        var failure = Assert.IsType<InvalidOperationException>(closed.InnerException);
        Assert.Equal("simulated dispatcher failure", failure.Message);
        await session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(thread.Join(TimeSpan.FromSeconds(2)), "The crashed overlay thread did not exit.");
    }

    [Fact]
    public async Task Dispatcher_crash_during_selection_hold_does_not_dispose_transferred_frame()
    {
        var directory = TestOutputPaths.NewTempDirectory(
            nameof(Dispatcher_crash_during_selection_hold_does_not_dispose_transferred_frame));
        var frame = new Bitmap(640, 400);
        var monitor = new Rectangle(0, 0, 640, 400);
        var windowFactory = new CrashAfterSelectionWindowFactory();
        await using var sessionFactory = new OverlaySessionFactory(
            new PluginLog(directory),
            new SingleCapture(new PointerMonitorCaptureResult(
                monitor,
                monitor,
                1,
                new System.Drawing.Point(320, 200),
                frame)),
            windowFactory,
            () => new StaDispatcher("test overlay crash hold"));
        var opened = await sessionFactory.OpenAsync(
                new OverlayLaunchOptions(
                    new OverlayOptions(8, 12),
                    TestUiStrings.English,
                    Providers,
                    SearchProviderIds.GoogleLens),
                CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(opened);
        await using var session = opened;
        var window = await windowFactory.Window.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(NativeMethods.GetCursorPos(out var originalPointer));
        VisualSelection? selection = null;
        try
        {
            var points = await window.Dispatcher.InvokeAsync(() =>
            {
                window.UpdateLayout();
                var input = window.VisualState.Selection.InputSurface;
                return (
                    Input: input,
                    Start: input.PointToScreen(new System.Windows.Point(80, 80)),
                    Finish: input.PointToScreen(new System.Windows.Point(300, 220)));
            });
            Assert.True(SetCursorPos((int)Math.Round(points.Start.X), (int)Math.Round(points.Start.Y)));
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            await WaitUntilAsync(
                async () => await window.Dispatcher.InvokeAsync(() => ReferenceEquals(Mouse.Captured, points.Input)),
                TimeSpan.FromSeconds(2));
            Assert.True(SetCursorPos((int)Math.Round(points.Finish.X), (int)Math.Round(points.Finish.Y)));
            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);

            Assert.IsType<VisualSelectionStarted>(
                await session.ReadCommandAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
            selection = Assert.IsType<VisualSelection>(
                await session.ReadCommandAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
            var closed = await Assert.ThrowsAsync<ChannelClosedException>(
                () => session.ReadCommandAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));

            var failure = Assert.IsType<InvalidOperationException>(closed.InnerException);
            Assert.Equal("failure during selection hold", failure.Message);
            Assert.True(window.FrameTransferred);
            Assert.Same(frame, selection.Selection.FrozenFrame);
            Assert.Equal(640, selection.Selection.FrozenFrame.Width);
            Assert.Equal(400, selection.Selection.FrozenFrame.Height);
        }
        finally
        {
            SetCursorPos(originalPointer.X, originalPointer.Y);
            selection?.Selection.Dispose();
        }

        Assert.Throws<ArgumentException>(() => frame.GetHbitmap());
    }

    [Fact]
    public async Task Repeated_sessions_reuse_one_dispatcher_thread_and_release_closed_windows()
    {
        var directory = TestOutputPaths.NewTempDirectory(
            nameof(Repeated_sessions_reuse_one_dispatcher_thread_and_release_closed_windows));
        var monitor = new Rectangle(0, 0, 640, 400);
        var windowFactory = new TrackingWindowFactory();
        await using var sessionFactory = new OverlaySessionFactory(
            new PluginLog(directory),
            new FactoryCapture(() => new PointerMonitorCaptureResult(
                monitor,
                monitor,
                1,
                new System.Drawing.Point(320, 200),
                new Bitmap(640, 400))),
            windowFactory,
            () => new StaDispatcher("test overlay reuse"));

        var threadIds = new HashSet<int>();
        var dispatchers = new HashSet<Dispatcher>();
        var weakWindows = new List<WeakReference<OverlayWindow>>();
        var weakFrames = new List<WeakReference<System.Windows.Media.Imaging.BitmapSource>>();

        for (var iteration = 0; iteration < 5; iteration++)
        {
            var opened = await OpenAndCloseSessionAsync(sessionFactory, windowFactory);
            threadIds.Add(opened.ThreadId);
            dispatchers.Add(opened.Dispatcher);
            weakWindows.Add(opened.Window);
            weakFrames.Add(opened.Frame);
        }

        var sharedDispatcher = Assert.Single(dispatchers);
        Assert.Single(threadIds);
        Assert.False(sharedDispatcher.HasShutdownStarted);

        var collected = await WaitForAllCollectedAsync(weakWindows, weakFrames, sharedDispatcher, TimeSpan.FromSeconds(5));
        Assert.True(collected, "Closed overlay windows or frozen frames were still rooted on the persistent dispatcher.");

        await sessionFactory.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(sharedDispatcher.HasShutdownFinished);
        var paceLogs = File.ReadAllLines(Path.Combine(directory, "plugin.log"))
            .Count(line => line.Contains("OverlayFramePaceProbe", StringComparison.Ordinal));
        Assert.Equal(5, paceLogs);
    }

    [Fact]
    public async Task Idle_dispatcher_exits_and_the_next_session_opens_on_a_new_one()
    {
        var directory = TestOutputPaths.NewTempDirectory(
            nameof(Idle_dispatcher_exits_and_the_next_session_opens_on_a_new_one));
        var monitor = new Rectangle(0, 0, 640, 400);
        var windowFactory = new TrackingWindowFactory();
        var time = new TimerCountingTimeProvider();
        var posts = 0;
        await using var sessionFactory = new OverlaySessionFactory(
            new PluginLog(directory),
            new FactoryCapture(() => new PointerMonitorCaptureResult(
                monitor,
                monitor,
                1,
                new System.Drawing.Point(320, 200),
                new Bitmap(640, 400))),
            windowFactory,
            () => new PostCountingDispatcher(new StaDispatcher("test overlay idle"), () => Interlocked.Increment(ref posts)),
            time);

        var idleTimeAfterReclaim = OverlaySessionFactory.DispatcherIdleTimeout - OverlaySessionFactory.ReclaimDelay;
        async Task ReachIdleWaitAsync(int closedSessions)
        {
            await WaitUntilAsync(() => Task.FromResult(time.Timers == closedSessions * 2 - 1), TimeSpan.FromSeconds(5));
            time.Advance(OverlaySessionFactory.ReclaimDelay);
            await WaitUntilAsync(() => Task.FromResult(time.Timers == closedSessions * 2), TimeSpan.FromSeconds(5));
        }

        var first = await OpenAndCloseSessionAsync(sessionFactory, windowFactory);
        await ReachIdleWaitAsync(closedSessions: 1);

        var nextWindow = windowFactory.ExpectNextWindow();
        var second = await sessionFactory.OpenAsync(LaunchOptions(), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(second);
        await using (second)
        {
            Assert.Same(first.Dispatcher, (await nextWindow.WaitAsync(TimeSpan.FromSeconds(5))).Dispatcher);
            var postsBefore = Volatile.Read(ref posts);
            time.Advance(idleTimeAfterReclaim);
            await WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref posts) > postsBefore), TimeSpan.FromSeconds(5));
            await first.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            Assert.False(first.Dispatcher.HasShutdownStarted);
            await second.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }

        await ReachIdleWaitAsync(closedSessions: 2);
        // The next open arrives while the retirement is already queued ahead of it.
        using (var dispatcherBlocked = new ManualResetEventSlim())
        {
            _ = first.Dispatcher.InvokeAsync(() => dispatcherBlocked.Wait(TimeSpan.FromSeconds(10)), DispatcherPriority.Send);
            var postsBefore = Volatile.Read(ref posts);
            time.Advance(idleTimeAfterReclaim);
            await WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref posts) > postsBefore), TimeSpan.FromSeconds(5));
            var racing = OpenAndCloseSessionAsync(sessionFactory, windowFactory);
            await WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref posts) > postsBefore + 1), TimeSpan.FromSeconds(5));
            dispatcherBlocked.Set();
            Assert.Same(first.Dispatcher, (await racing).Dispatcher);
        }

        await ReachIdleWaitAsync(closedSessions: 3);
        time.Advance(idleTimeAfterReclaim);
        await WaitUntilAsync(() => Task.FromResult(first.Dispatcher.HasShutdownFinished), TimeSpan.FromSeconds(5));

        var reopened = await OpenAndCloseSessionAsync(sessionFactory, windowFactory);
        Assert.NotSame(first.Dispatcher, reopened.Dispatcher);
    }

    [Fact]
    public async Task Persistent_dispatcher_recovers_after_unhandled_exception_and_opens_next_session()
    {
        var directory = TestOutputPaths.NewTempDirectory(
            nameof(Persistent_dispatcher_recovers_after_unhandled_exception_and_opens_next_session));
        var monitor = new Rectangle(0, 0, 640, 400);
        var windowFactory = new TrackingWindowFactory();
        await using var sessionFactory = new OverlaySessionFactory(
            new PluginLog(directory),
            new FactoryCapture(() => new PointerMonitorCaptureResult(
                monitor,
                monitor,
                1,
                new System.Drawing.Point(320, 200),
                new Bitmap(640, 400))),
            windowFactory,
            () => new StaDispatcher("test overlay recovery"));

        var firstReady = windowFactory.ExpectNextWindow();
        var first = await sessionFactory.OpenAsync(LaunchOptions(), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(first);
        var firstWindow = await firstReady.WaitAsync(TimeSpan.FromSeconds(5));
        var firstThreadId = firstWindow.Dispatcher.Thread.ManagedThreadId;

        await using (first)
        {
            _ = firstWindow.Dispatcher.BeginInvoke(
                () => throw new InvalidOperationException("simulated overlay crash"),
                DispatcherPriority.ContextIdle);

            var closed = await Assert.ThrowsAsync<ChannelClosedException>(
                () => first.ReadCommandAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
            var failure = Assert.IsType<InvalidOperationException>(closed.InnerException);
            Assert.Equal("simulated overlay crash", failure.Message);
        }

        var secondReady = windowFactory.ExpectNextWindow();
        var second = await sessionFactory.OpenAsync(LaunchOptions(), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(second);
        var secondWindow = await secondReady.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(firstThreadId, secondWindow.Dispatcher.Thread.ManagedThreadId);
        Assert.Same(firstWindow.Dispatcher, secondWindow.Dispatcher);

        await second.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await second.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Stop_completes_pending_open_with_null_and_rejects_new_opens()
    {
        var directory = TestOutputPaths.NewTempDirectory(
            nameof(Stop_completes_pending_open_with_null_and_rejects_new_opens));
        var dispatcher = new TestStaDispatcher();
        await using var sessionFactory = new OverlaySessionFactory(
            new PluginLog(directory),
            new FactoryCapture(() => throw new InvalidOperationException("capture should not run")),
            new TrackingWindowFactory(),
            () => dispatcher);

        var pending = sessionFactory.OpenAsync(LaunchOptions(), CancellationToken.None);
        Assert.False(pending.IsCompleted);

        await sessionFactory.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(await sessionFactory.OpenAsync(LaunchOptions(), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, dispatcher.StopCalls);
    }

    private static async Task<(
        int ThreadId,
        Dispatcher Dispatcher,
        WeakReference<OverlayWindow> Window,
        WeakReference<System.Windows.Media.Imaging.BitmapSource> Frame)>
        OpenAndCloseSessionAsync(OverlaySessionFactory factory, TrackingWindowFactory windowFactory)
    {
        var nextWindow = windowFactory.ExpectNextWindow();
        var session = await factory.OpenAsync(LaunchOptions(), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(session);
        await using (session)
        {
            var window = await nextWindow.WaitAsync(TimeSpan.FromSeconds(5));
            var threadId = window.Dispatcher.Thread.ManagedThreadId;
            var dispatcher = window.Dispatcher;
            var weakWindow = new WeakReference<OverlayWindow>(window);
            var weakFrame = await dispatcher.InvokeAsync(() =>
                new WeakReference<System.Windows.Media.Imaging.BitmapSource>(
                    Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapSource>(
                        window.VisualState.Selection.Screenshot.Source)));
            await session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
            return (threadId, dispatcher, weakWindow, weakFrame);
        }
    }

    private static async Task<bool> WaitForAllCollectedAsync(
        IReadOnlyList<WeakReference<OverlayWindow>> windows,
        IReadOnlyList<WeakReference<System.Windows.Media.Imaging.BitmapSource>> frames,
        Dispatcher dispatcher,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            // Flush idle dispatcher work so WPF releases any transient close/focus references on that thread.
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (windows.All(reference => !reference.TryGetTarget(out _)) &&
                frames.All(reference => !reference.TryGetTarget(out _)))
                return true;
            await Task.Delay(25);
        }
        return false;
    }

    private static OverlayLaunchOptions LaunchOptions() => new(
        new OverlayOptions(8, 12),
        TestUiStrings.English,
        Providers,
        SearchProviderIds.GoogleLens);

    private static void RunDispatcherLoop(OverlaySession session)
    {
        Exception? failure = null;
        try
        {
            Dispatcher.Run();
        }
        catch (Exception exception)
        {
            failure = exception;
            throw;
        }
        finally
        {
            session.Complete(failure);
        }
    }

    private static void RunCrashingOverlay(
        string logDirectory,
        TaskCompletionSource<OverlaySession> ready,
        TaskCompletionSource stopped)
    {
        using var frame = new Bitmap(640, 400);
        var monitor = new Rectangle(0, 0, 640, 400);
        var log = new PluginLog(logDirectory);
        var session = new OverlaySession(log);
        try
        {
            var window = new OverlayWindow(
                frame,
                monitor,
                monitor,
                1,
                new OverlayLaunchOptions(
                    new OverlayOptions(8, 12),
                    TestUiStrings.English,
                    Providers,
                    SearchProviderIds.GoogleLens),
                session.Publish,
                TestOverlayControllers.CreateFactory(),
                overscan: false);
            session.Attach(window);
            window.Show();
            window.Dispatcher.BeginInvoke(
                () => throw new InvalidOperationException("simulated dispatcher failure"),
                DispatcherPriority.ContextIdle);
            ready.TrySetResult(session);
            try
            {
                RunDispatcherLoop(session);
            }
            catch (InvalidOperationException exception) when (exception.Message == "simulated dispatcher failure")
            {
            }
        }
        catch (Exception exception)
        {
            session.Complete(exception);
            ready.TrySetException(exception);
        }
        finally
        {
            session.Complete();
            stopped.TrySetResult();
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(10);
        }
        Assert.Fail("the expected state was not reached in time");
    }

    private sealed class TimerCountingTimeProvider : TimeProvider
    {
        private readonly FakeTimeProvider _time = new();
        private int _timers;

        public int Timers => Volatile.Read(ref _timers);

        public void Advance(TimeSpan delta) => _time.Advance(delta);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = _time.CreateTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref _timers);
            return timer;
        }
    }

    private sealed class PostCountingDispatcher(IStaDispatcher inner, Action posted) : IStaDispatcher
    {
        public bool TryPost(Action action)
        {
            var accepted = inner.TryPost(action);
            posted();
            return accepted;
        }

        public void Send(Action action) => inner.Send(action);

        public Task StopAsync() => inner.StopAsync();

        public void Dispose() => inner.Dispose();
    }

    private sealed class SingleCapture(PointerMonitorCaptureResult result) : IPointerMonitorCapture
    {
        public PointerMonitorCaptureResult? Capture() => result;
    }

    private sealed class FactoryCapture(Func<PointerMonitorCaptureResult?> capture) : IPointerMonitorCapture
    {
        public PointerMonitorCaptureResult? Capture() => capture();
    }

    private sealed class TrackingWindowFactory : IOverlayWindowFactory
    {
        private TaskCompletionSource<OverlayWindow>? _next;

        public Task<OverlayWindow> ExpectNextWindow()
        {
            _next = new TaskCompletionSource<OverlayWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _next.Task;
        }

        public OverlayWindow Create(
            Bitmap frame,
            Rectangle monitor,
            Rectangle workArea,
            double scale,
            OverlayLaunchOptions options,
            Action<IOverlayCommand> publishCommand,
            System.Drawing.Point entranceOrigin)
        {
            var window = new OverlayWindow(
                frame,
                monitor,
                workArea,
                scale,
                options,
                publishCommand,
                TestOverlayControllers.CreateFactory(),
                overscan: false,
                entranceOrigin: entranceOrigin);
            var target = Interlocked.Exchange(ref _next, null);
            target?.TrySetResult(window);
            return window;
        }
    }

    private sealed class CrashAfterSelectionWindowFactory : IOverlayWindowFactory
    {
        internal TaskCompletionSource<OverlayWindow> Window { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public OverlayWindow Create(
            Bitmap frame,
            Rectangle monitor,
            Rectangle workArea,
            double scale,
            OverlayLaunchOptions options,
            Action<IOverlayCommand> publishCommand,
            System.Drawing.Point entranceOrigin)
        {
            OverlayWindow? window = null;
            window = new OverlayWindow(
                frame,
                monitor,
                workArea,
                scale,
                options,
                command =>
                {
                    publishCommand(command);
                    if (command is not VisualSelection) return;
                    window!.Dispatcher.BeginInvoke(
                        () => throw new InvalidOperationException("failure during selection hold"),
                        DispatcherPriority.ContextIdle);
                },
                TestOverlayControllers.CreateFactory(),
                overscan: false,
                entranceOrigin: entranceOrigin);
            Window.TrySetResult(window);
            return window;
        }
    }

    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);
}
