using PhotoBooth.Core.Printing;

namespace PhotoBooth.Infrastructure.Printing;

/// <param name="PrinterName">An installed printer.</param>
/// <param name="ImageBytes">The strip as PNG or JPEG.</param>
/// <param name="Paper">Paper to select, or null for the printer's default paper.</param>
/// <param name="OutputFile">Set for print-to-file printers: where the driver must write the document.</param>
public sealed record BackendPrintJob(
    string PrinterName,
    string DocumentName,
    byte[] ImageBytes,
    PaperOption? Paper,
    double StripWidthInches,
    double StripHeightInches,
    string? OutputFile);

/// <summary>
/// The thin layer over the operating system's printing API. <see cref="SystemPrinterService"/> makes the decisions
/// (which printer, which paper, where the output goes); the backend only does the platform call, so the decisions
/// can be tested with a scripted backend.
/// </summary>
public interface IPrintBackend
{
    /// <summary>The Windows default printer, or null when none is installed.</summary>
    string? DefaultPrinterName { get; }

    IReadOnlyList<string> GetInstalledPrinters();

    IReadOnlyList<PaperOption> GetPapers(string printerName);

    /// <summary>Blocks until the job has been handed to the spooler. Stops early when the token is cancelled.</summary>
    void Print(BackendPrintJob job, CancellationToken cancellationToken);
}
