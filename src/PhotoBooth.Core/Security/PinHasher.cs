using System.Security.Cryptography;

namespace PhotoBooth.Core.Security;

/// <summary>What is stored for the operator PIN: never the PIN itself.</summary>
public sealed record PinCredential(string Algorithm, int Iterations, byte[] Salt, byte[] Hash);

/// <summary>Salted PBKDF2-SHA256 hashing for the operator PIN, compared in constant time.</summary>
public sealed class PinHasher
{
    public const string AlgorithmName = "PBKDF2-SHA256";
    public const int DefaultIterations = 210_000;
    public const int SaltBytes = 16;
    public const int HashBytes = 32;

    // A damaged or hand-edited credential file must not be able to freeze the kiosk with a huge iteration count.
    private const int MaxIterations = 5_000_000;

    private readonly int _iterations;

    /// <param name="iterations">Cost of new hashes. Tests use a small number to stay fast; verification uses the stored cost.</param>
    public PinHasher(int iterations = DefaultIterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(iterations, MaxIterations);
        _iterations = iterations;
    }

    public PinCredential Hash(string pin)
    {
        ArgumentException.ThrowIfNullOrEmpty(pin);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, _iterations, HashAlgorithmName.SHA256, HashBytes);
        return new PinCredential(AlgorithmName, _iterations, salt, hash);
    }

    /// <summary>False for a wrong PIN and also for a credential this code does not understand.</summary>
    public bool Verify(string? pin, PinCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (string.IsNullOrEmpty(pin) || !IsUsable(credential))
        {
            return false;
        }

        var candidate = Rfc2898DeriveBytes.Pbkdf2(
            pin, credential.Salt, credential.Iterations, HashAlgorithmName.SHA256, credential.Hash.Length);
        return CryptographicOperations.FixedTimeEquals(candidate, credential.Hash);
    }

    public static bool IsUsable(PinCredential credential) =>
        credential.Algorithm == AlgorithmName
        && credential.Iterations is >= 1 and <= MaxIterations
        && credential.Salt is { Length: >= 8 }
        && credential.Hash is { Length: >= 16 };
}
