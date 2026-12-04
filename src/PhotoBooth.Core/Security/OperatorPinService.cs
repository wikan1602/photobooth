using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Abstractions;

namespace PhotoBooth.Core.Security;

public enum PinCheckStatus
{
    Accepted,
    Rejected,
    LockedOut,
    NotConfigured,
}

/// <param name="AttemptsLeft">Wrong guesses left before the lockout starts (only for <see cref="PinCheckStatus.Rejected"/>).</param>
/// <param name="RetryAfter">How long the lockout lasts (only for <see cref="PinCheckStatus.LockedOut"/>).</param>
public sealed record PinCheckResult(PinCheckStatus Status, int AttemptsLeft = 0, TimeSpan RetryAfter = default);

/// <summary>Wrong-PIN limit and how long the PIN pad stays locked afterwards.</summary>
public sealed record PinLockoutPolicy
{
    public int MaxFailedAttempts { get; init; } = 5;

    public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// The operator PIN: set once on first run, then checked to confirm cash payments (M4) and to open the admin
/// dashboard (M5). Repeated wrong guesses lock the pad for a while. The lockout lives in memory, so restarting
/// the app resets it; that is a known limit of this portfolio project.
/// </summary>
public sealed class OperatorPinService
{
    private readonly IPinStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<OperatorPinService> _logger;
    private readonly PinHasher _hasher;
    private readonly PinLockoutPolicy _policy;
    private readonly object _gate = new();

    private PinCredential? _credential;
    private bool _loaded;
    private int _failedAttempts;
    private DateTimeOffset _lockedUntil = DateTimeOffset.MinValue;

    public OperatorPinService(
        IPinStore store,
        TimeProvider time,
        ILogger<OperatorPinService>? logger = null,
        PinHasher? hasher = null,
        PinLockoutPolicy? policy = null)
    {
        _store = store;
        _time = time;
        _logger = logger ?? NullLogger<OperatorPinService>.Instance;
        _hasher = hasher ?? new PinHasher();
        _policy = policy ?? new PinLockoutPolicy();
        ArgumentOutOfRangeException.ThrowIfLessThan(_policy.MaxFailedAttempts, 1);
    }

    /// <exception cref="InvalidDataException">The stored PIN cannot be read; the operator has to reset it by hand.</exception>
    public async Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) =>
        await GetCredentialAsync(cancellationToken) is not null;

    /// <summary>Sets the PIN on first run. Changing an existing PIN is an admin feature that arrives in M5.</summary>
    /// <exception cref="ArgumentException">The PIN does not follow <see cref="PinPolicy"/>.</exception>
    /// <exception cref="InvalidOperationException">A PIN is already set.</exception>
    public async Task SetInitialPinAsync(string pin, CancellationToken cancellationToken = default)
    {
        if (PinPolicy.Validate(pin) is { } problem)
        {
            throw new ArgumentException(problem, nameof(pin));
        }

        if (await GetCredentialAsync(cancellationToken) is not null)
        {
            throw new InvalidOperationException("An operator PIN is already set.");
        }

        var credential = await Task.Run(() => _hasher.Hash(pin), cancellationToken);
        await _store.SaveAsync(credential, cancellationToken);
        lock (_gate)
        {
            _credential = credential;
            _loaded = true;
        }

        _logger.LogInformation("The operator PIN was set");
    }

    public async Task<PinCheckResult> VerifyAsync(string? pin, CancellationToken cancellationToken = default)
    {
        var credential = await GetCredentialAsync(cancellationToken);
        if (credential is null)
        {
            return new PinCheckResult(PinCheckStatus.NotConfigured);
        }

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (now < _lockedUntil)
            {
                return new PinCheckResult(PinCheckStatus.LockedOut, RetryAfter: _lockedUntil - now);
            }

            if (_lockedUntil != DateTimeOffset.MinValue)
            {
                // The lockout is over: everybody gets a fresh set of attempts.
                _lockedUntil = DateTimeOffset.MinValue;
                _failedAttempts = 0;
            }
        }

        var accepted = await Task.Run(() => _hasher.Verify(pin, credential), cancellationToken);

        lock (_gate)
        {
            if (accepted)
            {
                _failedAttempts = 0;
                return new PinCheckResult(PinCheckStatus.Accepted);
            }

            _failedAttempts++;
            if (_failedAttempts >= _policy.MaxFailedAttempts)
            {
                _lockedUntil = _time.GetUtcNow() + _policy.LockoutDuration;
                _logger.LogWarning(
                    "{Attempts} wrong operator PINs in a row; the PIN pad is locked for {Seconds} s",
                    _failedAttempts, _policy.LockoutDuration.TotalSeconds);
                return new PinCheckResult(PinCheckStatus.LockedOut, RetryAfter: _policy.LockoutDuration);
            }

            return new PinCheckResult(PinCheckStatus.Rejected, AttemptsLeft: _policy.MaxFailedAttempts - _failedAttempts);
        }
    }

    private async Task<PinCredential?> GetCredentialAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_loaded)
            {
                return _credential;
            }
        }

        var loaded = await _store.LoadAsync(cancellationToken);
        lock (_gate)
        {
            _credential = loaded;
            _loaded = true;
            return _credential;
        }
    }
}
