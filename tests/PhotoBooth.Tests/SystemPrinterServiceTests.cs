using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Printing;
using PhotoBooth.Infrastructure.Printing;
using PhotoBooth.Tests.Helpers;

namespace PhotoBooth.Tests;

public sealed class SystemPrinterServiceTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ScriptedPrintBackend _backend = new();

    public void Dispose() => _folder.Dispose();

    private SystemPrinterService Service(string? printer = null) => new(
        new PrinterOptions
        {
            PrinterName = printer,
            OutputDirectory = _folder.Path,
            OutputFileTimeout = TimeSpan.FromMilliseconds(300),
            OutputFilePollInterval = TimeSpan.FromMilliseconds(10),
        },
        _backend,
        TimeProvider.System,
        NullLogger<SystemPrinterService>.Instance);

    private static PrintJob Job(ImageFormat format = ImageFormat.Png, Guid? session = null) =>
        new(session ?? Guid.NewGuid(), new ImageData([1, 2, 3, 4], 600, 1800, format), 2, 6, 300);

    [Fact]
    public async Task Without_a_chosen_printer_the_windows_default_is_used()
    {
        await Service().PrintAsync(Job());

        var sent = Assert.Single(_backend.Jobs);
        Assert.Equal("Default Printer", sent.PrinterName);
        Assert.Equal([1, 2, 3, 4], sent.ImageBytes);
        Assert.Equal(2, sent.StripWidthInches);
        Assert.Equal(6, sent.StripHeightInches);
        Assert.Null(sent.OutputFile);
    }

    [Fact]
    public async Task A_chosen_printer_is_used_instead_of_the_default()
    {
        await Service("Photo Printer").PrintAsync(Job());

        Assert.Equal("Photo Printer", Assert.Single(_backend.Jobs).PrinterName);
    }

    [Fact]
    public async Task The_printer_name_is_matched_ignoring_case()
    {
        await Service("photo printer").PrintAsync(Job());

        Assert.Single(_backend.Jobs);
    }

    [Fact]
    public async Task A_printer_that_is_not_installed_fails_with_its_name_and_prints_nothing()
    {
        var failure = await Assert.ThrowsAsync<PrinterException>(() => Service("Ghost Printer").PrintAsync(Job()));

        Assert.Contains("Ghost Printer", failure.Message);
        Assert.Empty(_backend.Jobs);
    }

    [Fact]
    public async Task With_no_printer_at_all_the_job_fails_cleanly()
    {
        _backend.DefaultPrinterName = null;

        var failure = await Assert.ThrowsAsync<PrinterException>(() => Service().PrintAsync(Job()));

        Assert.Contains("No printer", failure.Message);
        Assert.Empty(_backend.Jobs);
    }

    [Fact]
    public async Task An_exact_2x6_paper_is_selected_when_the_printer_has_one()
    {
        _backend.Papers["Default Printer"] = [new("Letter", 8.5, 11), new("4x6", 4, 6), new("Strip 2x6", 2, 6)];

        await Service().PrintAsync(Job());

        Assert.Equal("Strip 2x6", Assert.Single(_backend.Jobs).Paper?.Name);
    }

    [Fact]
    public async Task Otherwise_the_smallest_paper_that_holds_the_strip_is_selected()
    {
        _backend.Papers["Default Printer"] = [new("Letter", 8.5, 11), new("4x6", 4, 6), new("Label", 2, 4)];

        await Service().PrintAsync(Job());

        Assert.Equal("4x6", Assert.Single(_backend.Jobs).Paper?.Name);
    }

    [Fact]
    public async Task When_no_paper_is_suitable_the_driver_default_is_left_alone()
    {
        _backend.Papers["Default Printer"] = [new("Label", 2, 4)];

        await Service().PrintAsync(Job());

        Assert.Null(Assert.Single(_backend.Jobs).Paper);
    }

    [Fact]
    public async Task The_pdf_printer_gets_a_file_in_the_output_folder_and_the_job_waits_for_it()
    {
        var session = Guid.Parse("83ed35b3-0000-0000-0000-000000000000");
        _backend.OnPrint = (job, _) => File.WriteAllBytes(job.OutputFile!, "%PDF-1.7 test"u8.ToArray());
        var service = Service("Microsoft Print to PDF");

        await service.PrintAsync(Job(session: session));

        var sent = Assert.Single(_backend.Jobs);
        Assert.Equal(_folder.Path, Path.GetDirectoryName(sent.OutputFile));
        Assert.Matches(new Regex(@"^strip-\d{8}-\d{6}-83ed35b3\.pdf$"), Path.GetFileName(sent.OutputFile!));
        Assert.Equal(sent.OutputFile, service.LastOutputFile);
        Assert.True(File.Exists(sent.OutputFile));
    }

    [Fact]
    public async Task The_pdf_may_appear_a_little_after_the_job_was_accepted()
    {
        _backend.OnPrint = (job, token) =>
        {
            var path = job.OutputFile!;
            _ = Task.Run(async () =>
            {
                await Task.Delay(80);
                await File.WriteAllBytesAsync(path, "%PDF-1.7 late"u8.ToArray());
            });
        };

        var service = Service("Microsoft Print to PDF");
        await service.PrintAsync(Job());

        Assert.True(File.Exists(service.LastOutputFile));
    }

    [Fact]
    public async Task A_job_that_never_produces_its_pdf_is_a_printer_error()
    {
        var service = Service("Microsoft Print to PDF");

        var failure = await Assert.ThrowsAsync<PrinterException>(() => service.PrintAsync(Job()));

        Assert.Contains("was not created", failure.Message);
        Assert.Null(service.LastOutputFile);
    }

    [Fact]
    public async Task A_paper_printer_gets_no_output_file()
    {
        var service = Service("Photo Printer");

        await service.PrintAsync(Job());

        Assert.Null(_backend.Jobs.Single().OutputFile);
        Assert.Null(service.LastOutputFile);
    }

    [Fact]
    public async Task Any_backend_failure_becomes_a_printer_error_with_the_cause_attached()
    {
        var cause = new InvalidOperationException("The printer is out of paper");
        _backend.OnPrint = (_, _) => throw cause;

        var failure = await Assert.ThrowsAsync<PrinterException>(() => Service().PrintAsync(Job()));

        Assert.Same(cause, failure.InnerException);
        Assert.Contains("out of paper", failure.Message);
    }

    [Fact]
    public async Task A_printer_exception_from_the_backend_passes_through_unchanged()
    {
        var original = new PrinterException("Printer 'X' is not available.");
        _backend.OnPrint = (_, _) => throw original;

        var failure = await Assert.ThrowsAsync<PrinterException>(() => Service().PrintAsync(Job()));

        Assert.Same(original, failure);
    }

    [Fact]
    public async Task A_failure_while_reading_the_paper_sizes_is_a_printer_error()
    {
        _backend.PaperFailure = new InvalidOperationException("spooler is not running");

        var failure = await Assert.ThrowsAsync<PrinterException>(() => Service().PrintAsync(Job()));

        Assert.Contains("spooler", failure.Message);
        Assert.Empty(_backend.Jobs);
    }

    [Fact]
    public async Task Raw_pixels_are_refused_because_the_printer_needs_an_encoded_image()
    {
        var failure = await Assert.ThrowsAsync<PrinterException>(() => Service().PrintAsync(Job(ImageFormat.Bgra32)));

        Assert.Contains("PNG or JPEG", failure.Message);
        Assert.Empty(_backend.Jobs);
    }

    [Fact]
    public async Task A_token_that_is_already_cancelled_stops_before_anything_is_sent()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().PrintAsync(Job(), cts.Token));

        Assert.Empty(_backend.Jobs);
    }

    [Fact]
    public async Task Cancelling_while_the_spooler_is_busy_is_a_cancellation_not_a_printer_error()
    {
        using var started = new ManualResetEventSlim();
        _backend.OnPrint = (_, token) =>
        {
            started.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
        };
        using var cts = new CancellationTokenSource();

        var print = Service().PrintAsync(Job(), cts.Token);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => print);
    }

    [Fact]
    public void The_description_names_the_printer_and_where_pdf_files_go()
    {
        Assert.Equal("Default Printer (Windows default)", Service().Description);
        Assert.Equal("Photo Printer", Service("Photo Printer").Description);
        Assert.Equal($"Microsoft Print to PDF -> {_folder.Path}", Service("Microsoft Print to PDF").Description);

        _backend.DefaultPrinterName = null;
        Assert.Equal("no printer found", Service().Description);
    }
}
