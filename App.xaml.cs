using System.Windows;

namespace DesktopBars;

/// <summary>Starts the dashboard and enforces a single DeskBars process per Windows session.</summary>
public partial class App : Application
{
    private Mutex? instance;

    /// <summary>Acquires the application instance lock before showing the dashboard.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        // Keep the original lock name so installations from different versions cannot run together.
        instance = new Mutex(initiallyOwned: true, @"Local\DesktopBars.Prototype", out var first);
        if (!first)
        {
            Shutdown();
            return;
        }
        base.OnStartup(e);
    }

    /// <summary>Releases the application instance lock when DeskBars shuts down.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();
        base.OnExit(e);
    }
}
