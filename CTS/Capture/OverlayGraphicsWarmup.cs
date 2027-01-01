using System.Windows.Interop;
using System.Windows.Threading;
using CircleToSearch.Interop;

namespace CircleToSearch.Capture;

// WPF creates its graphics device only for the first rendered window, which would delay the overlay's first
// frames. A hidden window makes the render thread create it before the overlay needs it.
// The thread that used the device keeps it after its windows close, so the window gets a thread of its own.
internal sealed class OverlayGraphicsWarmup : IDisposable
{
    private const string Name = "CircleToSearch overlay warm-up";

    private readonly StaDispatcher? _dispatcher;
    private HwndSource? _window;

    public OverlayGraphicsWarmup(PluginLog log)
    {
        // Without a warm-up the overlay only shows its first frames later, so a failure must not stop the session.
        try { _dispatcher = new StaDispatcher(Name); }
        catch (Exception exception)
        {
            log.SafeError(nameof(OverlayGraphicsWarmup), "start-warm-up-thread", exception);
            return;
        }
        _dispatcher.TryPost(() =>
        {
            // A lost graphics device is reported to every rendering thread and would otherwise end the process.
            Dispatcher.CurrentDispatcher.UnhandledException += (_, args) =>
            {
                args.Handled = true;
                log.SafeError(nameof(OverlayGraphicsWarmup), "render-warm-up-window", args.Exception);
            };
            try
            {
                _window = new HwndSource(new HwndSourceParameters(Name)
                {
                    WindowStyle = NativeMethods.WsPopup, Width = 0, Height = 0,
                });
            }
            catch (Exception exception)
            {
                log.SafeError(nameof(OverlayGraphicsWarmup), "create-warm-up-window", exception);
            }
        });
    }

    // WPF destroys the window when its dispatcher shuts down.
    public void Dispose() => _ = _dispatcher?.StopAsync();
}
