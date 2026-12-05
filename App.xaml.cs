using System.Threading;
using System.Windows;

namespace NekNotch;

public partial class App : Application
{
    // Held for the lifetime of the app so a second copy can tell one is already running.
    static Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new Mutex(true, @"Local\NekNotch.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            // Another Nek Notch is already running: don't open a second notch.
            Shutdown();
            return;
        }
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _singleInstance?.ReleaseMutex(); } catch { }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
