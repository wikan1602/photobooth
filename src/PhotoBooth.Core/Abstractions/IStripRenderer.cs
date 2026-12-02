using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Abstractions;

/// <summary>Composes the captured shots into the final 600x1800 strip. Implemented with SkiaSharp in Infrastructure.</summary>
public interface IStripRenderer
{
    Task<ImageData> RenderAsync(IReadOnlyList<ImageData> shots, StripSelection selection, CancellationToken cancellationToken = default);
}
