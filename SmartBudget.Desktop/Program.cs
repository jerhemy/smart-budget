using Avalonia;
using Avalonia.Logging;
using SmartBudget.Desktop.Services;

namespace SmartBudget.Desktop;

internal static class Program
{
    // Don't use any Avalonia, third-party APIs or any SynchronizationContext-reliant
    // code before AppMain is called: things aren't initialized yet.
    [STAThread]
    public static int Main(string[] args)
    {
        AppLog.Initialize();
        try
        {
            var code = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            AppLog.Info("App", $"Exited normally (code {code})");
            return code;
        }
        catch (Exception ex)
        {
            AppLog.Fatal("App", "Crashed", ex);
            throw;
        }
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .AfterSetup(_ => Logger.Sink = new AppLog.AvaloniaSink(LogEventLevel.Warning));
}
