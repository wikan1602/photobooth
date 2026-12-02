using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoBooth.App.ViewModels;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Session;
using PhotoBooth.Infrastructure.Fakes;
using Serilog;

namespace PhotoBooth.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private volatile bool _shuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ConfigureLogging();
        _services = BuildServices();

        // Last line of defence: log, abandon the session, and keep the kiosk alive.
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Fatal(args.Exception, "Unhandled UI exception");
            RecoverToIdle(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "Unhandled domain exception (terminating: {Terminating})", args.IsTerminating);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception");
            RecoverToIdle(args.Exception);
            args.SetObserved();
        };

        _services.GetRequiredService<MainWindow>().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;

        // Some devices are IAsyncDisposable only, which ServiceProvider.Dispose() refuses to handle.
        _services?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    /// <summary>Never throws: a failing error handler must not take the kiosk down.</summary>
    private void RecoverToIdle(Exception exception)
    {
        if (_shuttingDown || _services is null)
        {
            return;
        }

        try
        {
            _services.GetService<SessionController>()?.ReportUnhandledError(exception);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not return the session to Idle after an unhandled exception");
        }
    }

    private static void ConfigureLogging()
    {
        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoBooth", "logs");

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                Path.Combine(logDirectory, "photobooth-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }

    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();

        services.AddLogging(builder => builder.ClearProviders().AddSerilog(Log.Logger, dispose: false));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new BoothSettings());

        // M1 runs on fake devices only. Real implementations are selected here in later milestones.
        services.AddSingleton<FakeCameraProvider>();
        services.AddSingleton<ICameraProvider>(sp => sp.GetRequiredService<FakeCameraProvider>());
        services.AddSingleton<FakePrinterService>();
        services.AddSingleton<IPrinterService>(sp => sp.GetRequiredService<FakePrinterService>());
        services.AddSingleton<MockPaymentProvider>();
        services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<MockPaymentProvider>());
        services.AddSingleton<FakeStripRenderer>();
        services.AddSingleton<IStripRenderer>(sp => sp.GetRequiredService<FakeStripRenderer>());

        services.AddSingleton<SessionController>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<MainWindow>();

        return services.BuildServiceProvider();
    }
}
