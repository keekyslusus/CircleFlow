using System.IO;
using CircleToSearch.Capture;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class OverlayFramePaceProbeTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(TestOutputPaths.TempDirectory, "frame-pace-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new();

    public OverlayFramePaceProbeTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void SmoothFramesAreLoggedAsInfoAfterTheMeasuredSpan()
    {
        var probe = NewProbe();

        _time.Advance(TimeSpan.FromMilliseconds(30));
        for (var frame = 0; frame < 60 && !probe.IsFinished; frame++)
        {
            probe.RecordFrame();
            _time.Advance(TimeSpan.FromMilliseconds(17));
        }

        Assert.True(probe.IsFinished);
        var line = Assert.Single(LogLines());
        Assert.Contains("[INFO] OverlayFramePaceProbe overlay rendered 59 frame(s) in 1016 ms", line);
        Assert.Contains("first frame after 30 ms, render tier 2", line);
    }

    [Fact]
    public void FewFramesBeforeCloseAreLoggedAsStalled()
    {
        var probe = NewProbe();

        _time.Advance(TimeSpan.FromMilliseconds(900));
        probe.RecordFrame();
        _time.Advance(TimeSpan.FromMilliseconds(600));
        probe.Finish();

        var line = Assert.Single(LogLines());
        Assert.Contains("[WARN]", line);
        Assert.Contains("1 frame(s) in 1500 ms, first frame after 900 ms", line);
        Assert.Contains("WPF rendering looks stalled", line);
    }

    [Fact]
    public void OverlayClosedRightAwayIsNotJudged()
    {
        var probe = NewProbe();

        _time.Advance(TimeSpan.FromMilliseconds(100));
        probe.Finish();
        probe.Finish();

        var line = Assert.Single(LogLines());
        Assert.Contains("[INFO]", line);
        Assert.Contains("0 frame(s) in 100 ms, no frame", line);
    }

    private OverlayFramePaceProbe NewProbe() => new(new PluginLog(_directory), _time, renderTier: 2);

    private string[] LogLines() => File.ReadAllLines(Path.Combine(_directory, "plugin.log"));
}
