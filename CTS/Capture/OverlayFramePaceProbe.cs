using System.Windows.Media;
using System.Windows.Threading;

namespace CircleToSearch.Capture;

// When WPF's render thread degrades (seen after a WebView2 session on an AMD driver), the layered overlay
// shows no frames and nothing throws; only the pace of render passes on the overlay thread reveals it.
internal sealed class OverlayFramePaceProbe
{
    internal static readonly TimeSpan MeasuredSpan = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MinimumJudgedSpan = TimeSpan.FromMilliseconds(250);
    private const double StalledFramesPerSecond = 10;

    private readonly PluginLog _log;
    private readonly TimeProvider _time;
    private readonly int _renderTier;
    private readonly long _started;
    private long? _firstFrame;
    private int _frames;
    private Action? _detach;

    internal OverlayFramePaceProbe(PluginLog log, TimeProvider time, int renderTier)
    {
        _log = log;
        _time = time;
        _renderTier = renderTier;
        _started = time.GetTimestamp();
    }

    internal bool IsFinished { get; private set; }

    public static OverlayFramePaceProbe StartOnCurrentThread(PluginLog log)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var probe = new OverlayFramePaceProbe(log, TimeProvider.System, RenderCapability.Tier >> 16);
        EventHandler onRendering = (_, _) => probe.RecordFrame();
        EventHandler onShutdown = (_, _) => probe.Finish();
        CompositionTarget.Rendering += onRendering;
        dispatcher.ShutdownStarted += onShutdown;
        probe._detach = () =>
        {
            CompositionTarget.Rendering -= onRendering;
            dispatcher.ShutdownStarted -= onShutdown;
        };
        return probe;
    }

    internal void RecordFrame()
    {
        if (IsFinished) return;
        var now = _time.GetTimestamp();
        _firstFrame ??= now;
        _frames++;
        if (_time.GetElapsedTime(_started, now) >= MeasuredSpan) Finish();
    }

    internal void Finish()
    {
        if (IsFinished) return;
        IsFinished = true;
        _detach?.Invoke();
        _detach = null;

        var elapsed = _time.GetElapsedTime(_started);
        var firstFrame = _firstFrame is { } first
            ? $"first frame after {_time.GetElapsedTime(_started, first).TotalMilliseconds:0} ms"
            : "no frame";
        var message = $"overlay rendered {_frames} frame(s) in {elapsed.TotalMilliseconds:0} ms, " +
                      $"{firstFrame}, render tier {_renderTier}";
        if (IsStalled(elapsed))
            _log.Warn(nameof(OverlayFramePaceProbe), $"{message}; WPF rendering looks stalled");
        else
            _log.Info(nameof(OverlayFramePaceProbe), message);
    }

    private bool IsStalled(TimeSpan elapsed) =>
        elapsed >= MinimumJudgedSpan && _frames / elapsed.TotalSeconds < StalledFramesPerSecond;
}
