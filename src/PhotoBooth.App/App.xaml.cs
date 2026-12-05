using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoBooth.App.ViewModels;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Security;
using PhotoBooth.Core.Session;
using PhotoBooth.Infrastructure.Camera;
using PhotoBooth.Infrastructure.Fakes;
using PhotoBooth.Core.Templates;
using PhotoBooth.Infrastructure.Payments;
using PhotoBooth.Infrastructure.Persistence;
using PhotoBooth.Infrastructure.Printing;
using PhotoBooth.Infrastructure.Rendering;
using PhotoBooth.Infrastructure.Security;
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
            "Starting PhotoBooth (fake devices: {Fake}, camera index: {Index}, printer: {Printer}, data folder: {DataRoot}, kiosk: {Kiosk})",
            startup.FakeDevices, startup.CameraIndex,
            startup.UsesFakePrinter ? "fake" : startup.EffectivePrinterName ?? "Windows default", startup.DataRoot,
            startup.Kiosk);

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

        // A broken data folder or database must end with a clear message, not a silent crash.
        try
        {
            _services = BuildServices(startup);
            _services.GetRequiredService<SessionRecorder>(); // starts recording finished sessions
            _services.GetRequiredService<MainWindow>().Show();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "PhotoBooth could not start");
            MessageBox.Show(
                $"PhotoBooth could not start:\n\n{ex.Message}\n\nDetails are in the log folder:\n{LogDirectory}",
                "PhotoBooth", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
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

    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoBooth", "logs");

    private static void ConfigureLogging()
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                Path.Combine(LogDirectory, "photobooth-.log"),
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

        // History, settings and template preferences live in one SQLite file; paid strips are kept as PNG files.
        var store = new SqliteBoothStore(Path.Combine(startup.DataRoot, "photobooth.db"));
        services.AddSingleton(store);
        services.AddSingleton<ISessionStore>(store);
        services.AddSingleton<IBoothSettingsStore>(store);
        services.AddSingleton<ITemplatePreferencesStore>(store);
        services.AddSingleton<IStripArchive>(new FileStripArchive(Path.Combine(startup.DataRoot, "strips")));
        services.AddSingleton(LoadSettings(store));

        // Camera: real webcam by default, test-pattern camera with --fake.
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

        // Printer: the Windows printing system (GDI+) by default; a simulated one with --fake unless a printer
        // or PDF folder was asked for explicitly.
        if (startup.UsesFakePrinter)
        {
            services.AddSingleton<FakePrinterService>();
            services.AddSingleton<IPrinterService>(sp => sp.GetRequiredService<FakePrinterService>());
        }
        else
        {
            services.AddSingleton(new PrinterOptions
            {
                PrinterName = startup.EffectivePrinterName,
                OutputDirectory = startup.PdfDirectory ?? Path.Combine(startup.DataRoot, "prints"),
            });
            services.AddSingleton<IPrintBackend, GdiPrintBackend>();
            services.AddSingleton<SystemPrinterService>();
            services.AddSingleton<IPrinterService>(sp => sp.GetRequiredService<SystemPrinterService>());
        }

        // Payment: the attendant takes the cash and confirms with the operator PIN (no gateway in this project).
        services.AddSingleton<IPinStore>(new FilePinStore(Path.Combine(startup.DataRoot, "operator-pin.json")));
        services.AddSingleton<OperatorPinService>();
        services.AddSingleton<IPaymentProvider, ManualPinPaymentProvider>();

        // Templates are JSON files next to the executable; the strip is drawn with SkiaSharp.
        services.AddSingleton(sp => new JsonTemplateRepository(
            Path.Combine(AppContext.BaseDirectory, "templates"), sp.GetRequiredService<ILogger<JsonTemplateRepository>>()));
        services.AddSingleton<ITemplateRepository>(sp => new PreferredTemplateRepository(
            sp.GetRequiredService<JsonTemplateRepository>(), sp.GetRequiredService<ITemplatePreferencesStore>()));
        services.AddSingleton<IStripRenderer, SkiaStripRenderer>();

        services.AddSingleton<SessionController>();
        services.AddSingleton<SessionRecorder>();
        services.AddSingleton<AdminViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<MainWindow>();

        return services.BuildServiceProvider();
    }

    /// <summary>Saved settings if the operator ever saved some and they are still valid, else the defaults.</summary>
    private static BoothSettings LoadSettings(IBoothSettingsStore store)
    {
        try
        {
            var saved = Task.Run(() => store.LoadSettingsAsync()).GetAwaiter().GetResult();
            if (saved is not null)
            {
                saved.Validate();
                return saved;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Saved booth settings could not be used; starting with the defaults");
        }

        return new BoothSettings();
    }
}
