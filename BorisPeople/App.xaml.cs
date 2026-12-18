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

        // The last line of defence; every handler is meant to catch its own errors first.
        // An error raised on the UI thread is marked handled, so the app keeps running, and shown
        // in the main window's error bar.
        UnhandledException += (_, e) =>
        {
            Log.Error(e.Exception, "Unhandled UI exception");
            e.Handled = true;
            try
            {
                (_window as MainWindow)?.ShowUnexpectedError(e.Exception);
            }
            catch (Exception showError)
            {
                Log.Error(showError, "Couldn't show the unhandled exception");
            }
        };

        // A background-thread error can't be stopped from ending the process, but it is logged first.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
            LogManager.Flush();
        };

        // A failed task nobody awaited: log it and mark it observed so it is never escalated.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        InitializeComponent();
    }

    /// <summary>Started with --demo: shows a made-up organisation instead of the real directory.</summary>
    public static bool IsDemo { get; } = Environment.GetCommandLineArgs().Contains("--demo", StringComparer.OrdinalIgnoreCase);

    /// <summary>The app icon (title bar, taskbar, tray); also the exe's own icon.</summary>
    public static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "BorisPeople.ico");

    /// <summary>The app icon in a Santa hat, used through December (title bar, taskbar, tray).</summary>
    public static string ChristmasIconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "BorisPeopleChristmas.ico");

    /// <summary>The app icon in a gold party hat, used 1–7 January.</summary>
    public static string NewYearIconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "BorisPeopleNewYear.ico");

    /// <summary>The app icon with bunny ears, used from Good Friday to Easter Monday.</summary>
    public static string EasterIconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "BorisPeopleEaster.ico");

    /// <summary>The app icon in a witch hat, used 24–31 October.</summary>
    public static string HalloweenIconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "BorisPeopleHalloween.ico");

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Closed += (_, _) =>
        {
            Log.Info("Boris People closing");
            LogManager.Shutdown();
        };
        _window.Activate();

        // Started again by an automatic update: stay out of the way, as the old copy was.
        if (Environment.GetCommandLineArgs().Contains("--updated", StringComparer.OrdinalIgnoreCase))
        {
            (_window.AppWindow.Presenter as Microsoft.UI.Windowing.OverlappedPresenter)?.Minimize();
        }
    }
}
