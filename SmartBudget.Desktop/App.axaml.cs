using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SmartBudget.Application;
using SmartBudget.Desktop.Services;
using SmartBudget.Desktop.ViewModels;
using SmartBudget.Desktop.Views;
using SmartBudget.Domain.Abstractions.Infrastructure;

namespace SmartBudget.Desktop;

// Fully qualified: inside SmartBudget.*, "Application" resolves to the SmartBudget.Application namespace.
public partial class App : Avalonia.Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Exceptions thrown on the UI thread (event handlers, async void continuations, bindings)
        // land here first. Log them; Avalonia still terminates the app afterwards.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
            AppLog.Fatal("UI", "Unhandled exception on UI thread", e.Exception);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var store = new JsonSettingsStore(JsonSettingsStore.DefaultPath);
            var dialogs = new DialogService(desktop);
            AppLog.Info("App", $"Settings file: {JsonSettingsStore.DefaultPath}");
            var settings = store.Load();
            ThemeService.Apply(settings?.Theme);

            if (settings is null || string.IsNullOrWhiteSpace(settings.DataDirectory))
            {
                // First run: ask where the database should live, then start the real app.
                var setupVm = new SetupViewModel(settings, store, dialogs);
                var setup = new SetupWindow { DataContext = setupVm };
                setupVm.Completed += saved =>
                {
                    if (saved)
                        StartMainWindow(desktop, store, dialogs, store.Load()!);
                    setup.Close();
                };
                desktop.MainWindow = setup;
            }
            else
            {
                StartMainWindow(desktop, store, dialogs, settings);
            }

            desktop.Exit += (_, _) => _services?.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void StartMainWindow(
        IClassicDesktopStyleApplicationLifetime desktop,
        ISettingsStore store,
        IDialogService dialogs,
        AppSettings settings)
    {
        AppLog.Info("App", $"Data directory: {settings.DataDirectory}");
        _services = ServiceRegistration.Build(settings, store, dialogs);

        Directory.CreateDirectory(settings.DataDirectory);
        _services.GetRequiredService<IDbInitializer>().Initialize();

        var shell = _services.GetRequiredService<ShellViewModel>();
        var main = new MainWindow { DataContext = shell };
        desktop.MainWindow = main;
        main.Show();

        shell.InitializeAsync().ContinueWith(
            t => AppLog.Error("App", "Shell initialization failed", t.Exception),
            TaskContinuationOptions.OnlyOnFaulted);

        shell.Watch.Start();

        shell.Updates.Shutdown = () => desktop.Shutdown();
        _ = shell.Updates.RunAsync();
    }
}
