using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace CircleToSearch.Tests;

internal static class WpfTextServicesWarmup
{
    private const int UoiName = 2;
    private const uint DesktopReadObjects = 0x0001;

    // On an isolated desktop (no ctfmon.exe), if the first activating WPF window in testhost shuts down
    // its Dispatcher immediately, msctf.dll leaves its in-process Cicero loader broken and every subsequent
    // Window.Show() on a new STA thread stalls for 2 seconds. Warming TSF once without InvokeShutdown avoids it.
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (Assembly.GetEntryAssembly() == typeof(WpfTextServicesWarmup).Assembly) return;
        if (!IsOnIsolatedDesktop()) return;

        var thread = new Thread(() =>
        {
            try
            {
                var window = new Window
                {
                    Width = 1,
                    Height = 1,
                    Left = -32000,
                    Top = -32000,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    ShowInTaskbar = false,
                };
                window.Show();
                window.Close();
            }
            catch
            {
                // Best-effort warmup; never fail assembly load before tests start.
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(5));
    }

    private static bool IsOnIsolatedDesktop()
    {
        var threadDesktop = ReadDesktopName(GetThreadDesktop(GetCurrentThreadId()));
        if (string.IsNullOrEmpty(threadDesktop)) return false;

        var inputHandle = OpenInputDesktop(0, false, DesktopReadObjects);
        if (inputHandle == IntPtr.Zero) return true;
        try
        {
            var inputDesktop = ReadDesktopName(inputHandle);
            return !string.Equals(threadDesktop, inputDesktop, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseDesktop(inputHandle);
        }
    }

    private static string? ReadDesktopName(IntPtr desktop)
    {
        if (desktop == IntPtr.Zero) return null;
        var buffer = new StringBuilder(256);
        return GetUserObjectInformation(desktop, UoiName, buffer, buffer.Capacity * sizeof(char), out _)
            ? buffer.ToString()
            : null;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(
        IntPtr hObj,
        int nIndex,
        StringBuilder pvInfo,
        int nLength,
        out int lpnLengthNeeded);
}
