using CircleToSearch.MusicRecognition;
using CircleToSearch.MusicRecognition.Audio;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class MusicRecognitionSimulatorTests
{
    [Theory]
    [InlineData(MusicDebugScenario.NoMatch, MusicRecognitionStatus.NoMatch, false)]
    [InlineData(MusicDebugScenario.NoAudio, MusicRecognitionStatus.NoAudio, true)]
    [InlineData(MusicDebugScenario.DeviceError, MusicRecognitionStatus.DeviceError, true)]
    [InlineData(MusicDebugScenario.ServiceError, MusicRecognitionStatus.ServiceError, false)]
    [InlineData(MusicDebugScenario.RateLimited, MusicRecognitionStatus.RateLimited, false)]
    public async Task Scenario_emits_expected_frames_and_returns_local_outcome(
        MusicDebugScenario scenario,
        MusicRecognitionStatus expected,
        bool silentFrames)
    {
        var progress = new RecordingProgress();
        var simulator = new MusicRecognitionSimulator(
            TestUiStrings.English,
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(5));

        var outcome = await simulator.RecognizeAsync(scenario, progress, CancellationToken.None);

        Assert.Equal(expected, outcome.Status);
        Assert.Null(outcome.Recognition);
        Assert.NotEmpty(progress.Frames);
        if (silentFrames)
            Assert.All(progress.Frames, frame =>
            {
                Assert.Equal(0, frame.NormalizedLevel);
                Assert.Equal(0, frame.NormalizedPeak);
                Assert.False(frame.IsTransient);
            });
        else
            Assert.Contains(progress.Frames, frame => frame.NormalizedLevel > 0);
    }

    [Fact]
    public async Task Matched_scenario_uses_translated_fixture_metadata()
    {
        var simulator = new MusicRecognitionSimulator(TestUiStrings.English, TimeSpan.Zero);

        var outcome = await simulator.RecognizeAsync(
            MusicDebugScenario.Matched,
            null,
            CancellationToken.None);

        Assert.Equal(MusicRecognitionStatus.Matched, outcome.Status);
        Assert.Equal(TestUiStrings.English.DebugMusicTrackTitle, outcome.Recognition?.Title);
        Assert.Equal(TestUiStrings.English.DebugMusicTrackArtist, outcome.Recognition?.Artist);
    }

    [Fact]
    public async Task Simulation_reports_waveform_frames_before_result()
    {
        var progress = new RecordingProgress();
        var simulator = new MusicRecognitionSimulator(
            TestUiStrings.English,
            TimeSpan.FromMilliseconds(15),
            TimeSpan.FromMilliseconds(5));

        var outcome = await simulator.RecognizeAsync(
            MusicDebugScenario.NoMatch,
            progress,
            CancellationToken.None);

        Assert.Equal(MusicRecognitionStatus.NoMatch, outcome.Status);
        Assert.Equal(3, progress.Frames.Count);
        Assert.Contains(progress.Frames, frame => frame.NormalizedLevel > 0);
    }

    [Fact]
    public async Task Canceled_simulation_returns_canceled_without_a_result()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var simulator = new MusicRecognitionSimulator(
            TestUiStrings.English,
            TimeSpan.FromSeconds(1));

        var outcome = await simulator.RecognizeAsync(
            MusicDebugScenario.Matched,
            null,
            cancellation.Token);

        Assert.Equal(MusicRecognitionStatus.Canceled, outcome.Status);
        Assert.Null(outcome.Recognition);
    }

    [Theory]
    [InlineData(MusicDebugScenario.RippleSoft)]
    [InlineData(MusicDebugScenario.RippleMedium)]
    [InlineData(MusicDebugScenario.RippleStrong)]
    public async Task Ripple_scenarios_run_locally_until_canceled_and_emit_beats(
        MusicDebugScenario scenario)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var progress = new CancelOnTransientProgress(cancellation);
        var simulator = new MusicRecognitionSimulator(
            TestUiStrings.English,
            frameInterval: TimeSpan.FromMilliseconds(40));

        var outcome = await simulator.RecognizeAsync(scenario, progress, cancellation.Token);

        Assert.Equal(MusicRecognitionStatus.Canceled, outcome.Status);
        Assert.Contains(progress.Frames, frame => frame.IsTransient);
        Assert.All(progress.Frames, frame => Assert.InRange(frame.NormalizedLevel, 0, 1));
    }

    [Fact]
    public async Task Live_scenario_is_rejected_by_simulator()
    {
        var simulator = new MusicRecognitionSimulator(TestUiStrings.English, TimeSpan.Zero);

        await Assert.ThrowsAsync<ArgumentException>(() => simulator.RecognizeAsync(
            MusicDebugScenario.Live,
            null,
            CancellationToken.None));
    }

    private sealed class RecordingProgress : IMusicVisualizationProgress
    {
        public List<MusicVisualizationFrame> Frames { get; } = [];

        public void Report(MusicVisualizationFrame frame) => Frames.Add(frame);
    }

    private sealed class CancelOnTransientProgress(CancellationTokenSource cancellation)
        : IMusicVisualizationProgress
    {
        public List<MusicVisualizationFrame> Frames { get; } = [];

        public void Report(MusicVisualizationFrame frame)
        {
            Frames.Add(frame);
            if (frame.IsTransient) cancellation.Cancel();
        }
    }
}
