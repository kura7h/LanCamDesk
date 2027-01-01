using Avalonia;
using LanCamDesk.Desktop.Services;

namespace LanCamDesk.Desktop;

internal static class Program
{
    // Avalonia configuration; do not use Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called.
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLog.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        AppLog.Info($"LanCamDesk {typeof(Program).Assembly.GetName().Version} starting.");
        var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        AppLog.Info($"LanCamDesk exited with code {exitCode}.");
        return exitCode;
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
