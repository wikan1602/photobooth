namespace PhotoBooth.Core.Templates;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsInside(int canvasWidth, int canvasHeight) =>
        X >= 0 && Y >= 0 && Width > 0 && Height > 0 && Right <= canvasWidth && Bottom <= canvasHeight;

    public bool Overlaps(PixelRect other) =>
        X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;
}
