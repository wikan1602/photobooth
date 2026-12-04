using PhotoBooth.Core.Security;

namespace PhotoBooth.Core.Abstractions;

/// <summary>Where the hashed operator PIN is kept (a file in the MVP).</summary>
public interface IPinStore
{
    /// <returns>The stored credential, or null when no PIN has been set yet.</returns>
    /// <exception cref="InvalidDataException">A credential exists but cannot be read. It is never treated as "not set".</exception>
    Task<PinCredential?> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(PinCredential credential, CancellationToken cancellationToken = default);
}
