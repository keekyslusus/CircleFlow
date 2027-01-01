using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CircleToSearch.Interop;

// A closed window on a thread that keeps running still holds WPF's graphics device for the whole process, over
// 100 MB once an overlay has rendered, until the thread creates its next window. An invisible software-rendered
// window releases the device without creating a new one.
internal static class ClosedWindowGraphics
{
    // Tooltips have windows of their own that outlive the closed one while they fade out.
    private static readonly TimeSpan PopupFadeTime = TimeSpan.FromMilliseconds(500);

    public static void ReleaseAfterClose(Window window, PluginLog log) => window.Closed += (_, _) =>
    {
        var timer = new DispatcherTimer(DispatcherPriority.ContextIdle, window.Dispatcher) { Interval = PopupFadeTime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Release(log);
        };
        timer.Start();
    };

    private static void Release(PluginLog log)
    {
        try
        {
            using var source = new HwndSource(new HwndSourceParameters("CircleToSearch graphics release")
            {
                WindowStyle = NativeMethods.WsPopup, Width = 0, Height = 0,
            });
            if (source.CompositionTarget is { } target) target.RenderMode = RenderMode.SoftwareOnly;
        }
        catch (Exception exception)
        {
            log.SafeError(nameof(ClosedWindowGraphics), "release-closed-window-graphics", exception);
        }
    }
}
