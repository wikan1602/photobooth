using System.Globalization;
using Microsoft.Extensions.Logging;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Printing;

namespace PhotoBooth.Infrastructure.Printing;

/// <summary>
/// Prints the finished strip on a Windows printer at 2 x 6 in. Every failure surfaces as a
/// <see cref="PrinterException"/> so the controller can retry and then return to Idle.
/// </summary>
public sealed class SystemPrinterService : IPrinterService
{
    private readonly PrinterOptions _options;
    private readonly IPrintBackend _backend;
    private readonly TimeProvider _time;
    private readonly ILogger<SystemPrinterService> _logger;

    public SystemPrinterService(
        PrinterOptions options, IPrintBackend backend, TimeProvider time, ILogger<SystemPrinterService> logger)
    {
        _options = options;
        _backend = backend;
        _time = time;
        _logger = logger;
    }

    /// <summary>The PDF written by the most recent job to a print-to-file printer, for tests and the print check.</summary>
    public string? LastOutputFile { get; private set; }

    /// <summary>Short description for the operator screen, for example "Microsoft Print to PDF -> C:\...\prints".</summary>
    public string Description
    {
        get
        {
            string? name;
            try
            {
                name = _options.PrinterName ?? _backend.DefaultPrinterName;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not look up the default printer");
                name = null;
            }

            if (name is null)
            {
                return "no printer found";
            }

            var label = _options.PrinterName is null ? $"{name} (Windows default)" : name;
            return PrinterOptions.IsFilePrinter(name) ? $"{label} -> {_options.OutputDirectory}" : label;
        }
    }

    public async Task PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (job.Strip.Format is not (ImageFormat.Png or ImageFormat.Jpeg))
        {
            throw new PrinterException($"The printer needs a PNG or JPEG strip, not {job.Strip.Format}.");
        }

        var request = Prepare(job);
        _logger.LogInformation(
            "Printing session {SessionId} on '{Printer}' (paper: {Paper}, file: {File})",
            job.SessionId, request.PrinterName, request.Paper?.Name ?? "driver default", request.OutputFile ?? "-");

        try
        {
            await Task.Run(() => _backend.Print(request, cancellationToken), cancellationToken)
                .WaitAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not PrinterException)
        {
            throw new PrinterException($"Printing on '{request.PrinterName}' failed: {ex.Message}", ex);
        }

        // A backend that stopped because it was cancelled returns normally; that must not count as "printed".
        cancellationToken.ThrowIfCancellationRequested();

        if (request.OutputFile is { } file)
        {
            await WaitForFileAsync(file, cancellationToken);
            LastOutputFile = file;
            _logger.LogInformation("Print job saved as {File}", file);
        }
        else
        {
            _logger.LogInformation("Print job for session {SessionId} was sent to '{Printer}'", job.SessionId, request.PrinterName);
        }
    }

    private BackendPrintJob Prepare(PrintJob job)
    {
        string printer;
        IReadOnlyList<PaperOption> papers;
        try
        {
            printer = _options.PrinterName ?? _backend.DefaultPrinterName
                ?? throw new PrinterException("No printer is installed.");
            if (!_backend.GetInstalledPrinters().Contains(printer, StringComparer.OrdinalIgnoreCase))
            {
                throw new PrinterException($"Printer '{printer}' is not installed.");
            }

            papers = _backend.GetPapers(printer);
        }
        catch (Exception ex) when (ex is not PrinterException)
        {
            throw new PrinterException($"Could not query the printer: {ex.Message}", ex);
        }

        var paper = PrintPlanner.ChoosePaper(papers, job.WidthInches, job.HeightInches);
        string? outputFile = null;
        if (PrinterOptions.IsFilePrinter(printer))
        {
            var stamp = _time.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            outputFile = Path.Combine(_options.OutputDirectory, $"strip-{stamp}-{job.SessionId.ToString("N")[..8]}.pdf");
        }

        return new BackendPrintJob(
            printer, $"PhotoBooth strip {job.SessionId.ToString("N")[..8]}", job.Strip.Bytes, paper,
            job.WidthInches, job.HeightInches, outputFile);
    }

    /// <summary>
    /// The driver writes the PDF a moment after the job was accepted. Success means the file exists and is no longer
    /// held open by the spooler; otherwise a "successful" print would not have produced anything.
    /// </summary>
    private async Task WaitForFileAsync(string path, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(_options.OutputFileTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            while (true)
            {
                if (IsComplete(path))
                {
                    return;
                }

                await Task.Delay(_options.OutputFilePollInterval, _time, linked.Token);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new PrinterException($"The print job was accepted but {Path.GetFileName(path)} was not created.");
        }
    }

    private static bool IsComplete(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return stream.Length > 0;
        }
        catch (IOException)
        {
            return false; // missing or still being written
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
