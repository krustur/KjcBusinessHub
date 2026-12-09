using System;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using KjcBusinessHub.Application.Services;
using KjcBusinessHub.Infrastructure;
using KjcBusinessHub.UI.Updates;
using KjcBusinessHub.UI.ViewModels;
using KjcBusinessHub.UI.Views;
using KjcBusinessHub.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using AvalApp = Avalonia.Application;

namespace KjcBusinessHub.UI;

public partial class App : AvalApp
{
    private IServiceProvider? _serviceProvider;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var runtime = Program.RuntimeProfile;
        var appDataDir = runtime.StorageRoot;
        Directory.CreateDirectory(appDataDir); // idempotent — directory was already created in Main()

        // Rolling file: one file per day, keep 7 days
        var logPath = Path.Combine(appDataDir, "logs", "kjcbusinesshub-.log");
        Log.Logger = new LoggerConfiguration()
            // .MinimumLevel.Debug()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
            .WriteTo.File(
                path: logPath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        LogStorageRelocation(Program.StorageRelocation);

        var services = new ServiceCollection();

        // Use a fixed SQLite path in local app data
        var dbPath = runtime.DatabasePath;
        var settingsPath = runtime.SettingsPath;

        services.AddInfrastructure($"Data Source={dbPath}", settingsPath);
        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddSerilog(dispose: true);
        });

        services.AddSingleton(runtime);

        // Register view models
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<AppViewModel>();
        services.AddTransient<DebitableDaysViewModel>();
        services.AddTransient<CalendarViewModel>();
        services.AddTransient<MainWindowViewModel>();
        services.AddSingleton<IAppUpdater, VelopackAppUpdater>();
        services.AddSingleton<UpdateService>();

        _serviceProvider = services.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = _serviceProvider.GetRequiredService<MainWindowViewModel>()
            };

            var mainWindow = (MainWindow)desktop.MainWindow;
            if (runtime.IsDevelopment)
            {
                mainWindow.Title = string.IsNullOrWhiteSpace(mainWindow.Title)
                    ? "KJC Business Hub (Development)"
                    : $"{mainWindow.Title} (Development)";
            }

            mainWindow.Configure(
                _serviceProvider.GetRequiredService<MainWindowViewModel>(),
                _serviceProvider.GetRequiredService<ISettingsService>(),
                _serviceProvider.GetRequiredService<UpdateService>());

            desktop.Exit += (_, _) =>
            {
                _serviceProvider.GetService<FileWatcherService>()?.Stop();
                (_serviceProvider as IDisposable)?.Dispose();
                Log.CloseAndFlush();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void LogStorageRelocation(StorageRelocationResult? relocation)
    {
        if (relocation is null)
        {
            return;
        }

        foreach (var notice in relocation.Notices)
        {
            Log.Information("Storage relocation: {Message}", notice);
        }

        foreach (var warning in relocation.Warnings)
        {
            Log.Warning("Storage relocation: {Message}", warning);
        }
    }
}