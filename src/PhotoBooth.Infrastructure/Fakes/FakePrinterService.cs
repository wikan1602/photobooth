using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;

namespace PhotoBooth.Infrastructure.Fakes;

/// <summary>Printer stand-in that records jobs and can be told to fail.</summary>
public sealed class FakePrinterService : IPrinterService
{
    private readonly object _lock = new();
    private readonly List<PrintJob> _jobs = [];
    private int _failuresRemaining;

    /// <summary>Jobs that were accepted by the fake printer.</summary>
    public IReadOnlyList<PrintJob> Jobs
    {
        get { lock (_lock) { return _jobs.ToArray(); } }
    }

    /// <summary>Total calls to <see cref="PrintAsync"/>, including failed ones.</summary>
    public int Attempts { get; private set; }

    /// <summary>Every print fails until this is set back to false.</summary>
    public bool FailAlways { get; set; }

    /// <summary>When true, prints never complete (until cancelled) to exercise the print timeout.</summary>
    public bool Hang { get; set; }

    /// <summary>The next <paramref name="count"/> attempts fail, then printing works again.</summary>
    public void FailNext(int count)
    {
        lock (_lock)
        {
            _failuresRemaining = count;
        }
    }

    public async Task PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool fail;
        lock (_lock)
        {
            Attempts++;
            fail = FailAlways || _failuresRemaining > 0;
            if (_failuresRemaining > 0)
            {
                _failuresRemaining--;
            }
        }

        if (Hang)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (fail)
        {
            throw new PrinterException("Simulated: printer is out of paper.");
        }

        lock (_lock)
        {
            _jobs.Add(job);
        }
    }
}
