using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Printing;
using PhotoBooth.Core.Security;
using PhotoBooth.Infrastructure.Printing;

namespace PhotoBooth.Tests.Helpers;

/// <summary>Keeps the credential in memory and counts how often it was loaded and saved.</summary>
public sealed class InMemoryPinStore : IPinStore
{
    public PinCredential? Credential { get; set; }

    public int Saves { get; private set; }

    public Exception? LoadFailure { get; set; }

    public Task<PinCredential?> LoadAsync(CancellationToken cancellationToken = default) =>
        LoadFailure is { } failure ? Task.FromException<PinCredential?>(failure) : Task.FromResult(Credential);

    public Task SaveAsync(PinCredential credential, CancellationToken cancellationToken = default)
    {
        Credential = credential;
        Saves++;
        return Task.CompletedTask;
    }
}

/// <summary>An operator PIN service with a cheap hash and manual time, already set up with <see cref="Pin"/>.</summary>
public sealed class PinFixture
{
    public const string Pin = "4821";

    public PinFixture(bool configured = true, PinLockoutPolicy? policy = null)
    {
        Service = new OperatorPinService(Store, Time, null, new PinHasher(iterations: 4), policy);
        if (configured)
        {
            Service.SetInitialPinAsync(Pin).GetAwaiter().GetResult();
        }
    }

    public InMemoryPinStore Store { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public OperatorPinService Service { get; }
}

/// <summary>A printing backend that records jobs instead of printing, so the service's decisions can be tested.</summary>
public sealed class ScriptedPrintBackend : IPrintBackend
{
    public string? DefaultPrinterName { get; set; } = "Default Printer";

    public List<string> Installed { get; } = ["Default Printer", "Microsoft Print to PDF", "Photo Printer"];

    public Dictionary<string, List<PaperOption>> Papers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<BackendPrintJob> Jobs { get; } = [];

    /// <summary>Runs inside <see cref="Print"/>, for example to create the output file or to throw.</summary>
    public Action<BackendPrintJob, CancellationToken>? OnPrint { get; set; }

    public Exception? PaperFailure { get; set; }

    public IReadOnlyList<string> GetInstalledPrinters() => Installed;

    public IReadOnlyList<PaperOption> GetPapers(string printerName)
    {
        if (PaperFailure is { } failure)
        {
            throw failure;
        }

        return Papers.TryGetValue(printerName, out var papers) ? papers : [];
    }

    public void Print(BackendPrintJob job, CancellationToken cancellationToken)
    {
        Jobs.Add(job);
        OnPrint?.Invoke(job, cancellationToken);
    }
}
