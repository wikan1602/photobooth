using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Infrastructure.Fakes;

/// <summary>
/// Renderer stand-in for M1/M2. It reports the real strip size but returns placeholder bytes that are not
/// a decodable image. The SkiaSharp renderer replaces it in M3.
/// </summary>
public sealed class FakeStripRenderer : IStripRenderer
{
    private int _failuresRemaining;

    public int RenderCount { get; private set; }

    public StripSelection? LastSelection { get; private set; }

    public int LastShotCount { get; private set; }

    public void FailNext(int count) => _failuresRemaining = count;

    public Task<ImageData> RenderAsync(IReadOnlyList<ImageData> shots, StripSelection selection, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_failuresRemaining > 0)
        {
            _failuresRemaining--;
            throw new InvalidOperationException("Simulated: renderer failure.");
        }

        RenderCount++;
        LastSelection = selection;
        LastShotCount = shots.Count;
        var strip = new ImageData(new byte[16], StripSpec.PixelWidth, StripSpec.PixelHeight, ImageFormat.Png);
        return Task.FromResult(strip);
    }
}
