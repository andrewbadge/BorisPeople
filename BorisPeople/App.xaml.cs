using Microsoft.UI.Xaml;
using NLog;

namespace BorisPeople;

public partial class App : Application
{
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();
    private Window? _window;

    public App()
    {
        Log.Info("Boris People {Version} starting", typeof(App).Assembly.GetName().Version);

        // Log anything that would otherwise crash the app silently.
        UnhandledException += (_, e) => Log.Fatal(e.Exception, "Unhandled UI exception");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
            LogManager.Flush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error(e.Exception, "Unobserved task exception");

        InitializeComponent();
    }

    /// <summary>Started with --demo: shows a made-up organisation instead of the real directory.</summary>
    public static bool IsDemo { get; } = Environment.GetCommandLineArgs().Contains("--demo", StringComparer.OrdinalIgnoreCase);

    /// <summary>The app icon (title bar, taskbar, tray); also the exe's own icon.</summary>
    public static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "BorisPeople.ico");

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Closed += (_, _) =>
        {
            Log.Info("Boris People closing");
            LogManager.Shutdown();
        };
        _window.Activate();
    }
}
