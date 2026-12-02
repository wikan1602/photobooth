using PhotoBooth.Core.Templates;

namespace PhotoBooth.Core.Abstractions;

/// <summary>Source of strip templates and the image files they reference.</summary>
public interface ITemplateRepository
{
    /// <summary>All usable templates. Broken ones are left out (and reported by the implementation).</summary>
    Task<IReadOnlyList<StripTemplate>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<StripTemplate?> GetAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Reads an image the template refers to by its relative path.</summary>
    Task<byte[]> ReadAssetAsync(string templateId, string relativePath, CancellationToken cancellationToken = default);
}
