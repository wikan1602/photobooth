using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoBooth.App.ViewModels;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Session;
using PhotoBooth.Infrastructure.Camera;
using PhotoBooth.Infrastructure.Fakes;
using PhotoBooth.Infrastructure.Rendering;
using PhotoBooth.Infrastructure.Templates;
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
        var startup = StartupOptions.Parse(e.Args);
        foreach (var warning in startup.Warnings)
        {
            Log.Warning("Startup: {Warning}", warning);
        }

        Log.Information(
            "Starting PhotoBooth (fake devices: {Fake}, camera index: {Index})", startup.FakeDevices, startup.CameraIndex);
        _services = BuildServices(startup);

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

    private static ServiceProvider BuildServices(StartupOptions startup)
    {
        var services = new ServiceCollection();

        services.AddLogging(builder => builder.ClearProviders().AddSerilog(Log.Logger, dispose: false));

        services.AddSingleton(startup);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new BoothSettings());

        // Camera: real webcam by default, test-pattern camera with --fake. Printer and payment are still
        // fakes; the real ones are selected here in M4.
        if (startup.FakeDevices)
        {
            services.AddSingleton(new FakeCameraProvider { EmitPreviewFrames = true, Width = 640, Height = 480 });
            services.AddSingleton<ICameraProvider>(sp => sp.GetRequiredService<FakeCameraProvider>());
        }
        else
        {
            services.AddSingleton(new WebcamOptions { DeviceIndex = startup.CameraIndex });
            services.AddSingleton<IVideoSourceFactory, OpenCvVideoSourceFactory>();
            services.AddSingleton<ICameraProvider, WebcamCameraProvider>();
        }

        services.AddSingleton<FakePrinterService>();
        services.AddSingleton<IPrinterService>(sp => sp.GetRequiredService<FakePrinterService>());
        services.AddSingleton<MockPaymentProvider>();
        services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<MockPaymentProvider>());

        // Templates are JSON files next to the executable; the strip is drawn with SkiaSharp.
        services.AddSingleton(sp => new JsonTemplateRepository(
            Path.Combine(AppContext.BaseDirectory, "templates"), sp.GetRequiredService<ILogger<JsonTemplateRepository>>()));
        services.AddSingleton<ITemplateRepository>(sp => sp.GetRequiredService<JsonTemplateRepository>());
        services.AddSingleton<IStripRenderer, SkiaStripRenderer>();

        services.AddSingleton<SessionController>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<MainWindow>();

        return services.BuildServiceProvider();
    }
}
