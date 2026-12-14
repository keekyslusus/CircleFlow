using System.IO;
using CircleToSearch.Shell;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class UiThreadResponsivenessMonitorTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(TestOutputPaths.TempDirectory, "ui-monitor-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new();
    private readonly Queue<Action> _uiQueue = new();
    private readonly UiThreadResponsivenessMonitor _monitor;

    public UiThreadResponsivenessMonitorTests()
    {
        Directory.CreateDirectory(_directory);
        _monitor = new UiThreadResponsivenessMonitor(_uiQueue.Enqueue, _time, new PluginLog(_directory));
    }

    public void Dispose()
    {
        _monitor.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ResponsiveUiThreadLogsNothing()
    {
        for (var tick = 0; tick < 5; tick++)
        {
            _monitor.Probe();
            _time.Advance(TimeSpan.FromMilliseconds(40));
            RunUiQueue();
            _time.Advance(UiThreadResponsivenessMonitor.ProbeInterval);
        }

        Assert.Empty(LogLines());
    }

    [Fact]
    public void StallIsReportedOnceWhileItLastsAndAgainWhenTheThreadResponds()
    {
        _monitor.Probe();
        for (var tick = 0; tick < 6; tick++)
        {
            _time.Advance(UiThreadResponsivenessMonitor.ProbeInterval);
            _monitor.Probe();
        }
        Assert.Single(_uiQueue);

        RunUiQueue();

        var lines = LogLines();
        Assert.Equal(2, lines.Length);
        Assert.Contains("[WARN] UiThreadResponsivenessMonitor main UI thread has not responded for 3000 ms", lines[0]);
        Assert.Contains("main UI thread responded again after 6000 ms", lines[1]);
    }

    [Fact]
    public void SlowReplyBetweenProbesIsReportedWhenItArrives()
    {
        _monitor.Probe();
        _time.Advance(TimeSpan.FromMilliseconds(3500));
        RunUiQueue();

        var line = Assert.Single(LogLines());
        Assert.Contains("[WARN] UiThreadResponsivenessMonitor main UI thread responded after 3500 ms", line);
    }

    [Fact]
    public void StartProbesOnTheIntervalUntilDisposed()
    {
        _monitor.Start();
        _time.Advance(UiThreadResponsivenessMonitor.ProbeInterval);
        Assert.Single(_uiQueue);
        RunUiQueue();

        _monitor.Dispose();
        _time.Advance(UiThreadResponsivenessMonitor.ProbeInterval * 3);
        Assert.Empty(_uiQueue);
    }

    private void RunUiQueue()
    {
        while (_uiQueue.TryDequeue(out var action)) action();
    }

    private string[] LogLines()
    {
        var path = Path.Combine(_directory, "plugin.log");
        return File.Exists(path) ? File.ReadAllLines(path) : [];
    }
}
