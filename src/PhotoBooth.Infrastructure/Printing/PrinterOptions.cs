namespace PhotoBooth.Infrastructure.Printing;

public sealed record PrinterOptions
{
    /// <summary>Installed printer to use; null means the Windows default printer.</summary>
    public string? PrinterName { get; init; }

    /// <summary>
    /// Where jobs for a "print to file" printer (Microsoft Print to PDF) are saved. Those printers would otherwise
    /// open a Save As dialog, which a kiosk cannot answer.
    /// </summary>
    public string OutputDirectory { get; init; } = DefaultOutputDirectory();

    /// <summary>How long to wait for the PDF to appear after the job was handed to the spooler.</summary>
    public TimeSpan OutputFileTimeout { get; init; } = TimeSpan.FromSeconds(20);

    public TimeSpan OutputFilePollInterval { get; init; } = TimeSpan.FromMilliseconds(200);

    public static string DefaultOutputDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoBooth", "prints");

    /// <summary>Printers that write a file instead of paper. Only the PDF one is supported.</summary>
    public static bool IsFilePrinter(string printerName) =>
        string.Equals(printerName, "Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase);
}
