using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Abstractions;

/// <summary>A rendered strip plus the physical size it must be printed at.</summary>
public sealed record PrintJob(Guid SessionId, ImageData Strip, double WidthInches, double HeightInches, int Dpi);

public interface IPrinterService
{
    /// <exception cref="Exceptions.PrinterException">The printer rejected or failed the job.</exception>
    Task PrintAsync(PrintJob job, CancellationToken cancellationToken = default);
}
