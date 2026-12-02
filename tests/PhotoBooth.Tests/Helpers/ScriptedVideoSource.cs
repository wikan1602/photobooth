using System.Buffers.Binary;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;
using PhotoBooth.Infrastructure.Camera;

namespace PhotoBooth.Tests.Helpers;

/// <summary>Frames whose first four bytes carry an id, so tests can tell which frame they received.</summary>
public static class TestFrames
{
    public static ImageData Create(int id, int width = 8, int height = 6)
    {
        var bytes = new byte[width * height * 4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, id);
        return new ImageData(bytes, width, height, ImageFormat.Bgra32);
    }

    public static int IdOf(ImageData frame) => BinaryPrimitives.ReadInt32LittleEndian(frame.Bytes);
}

/// <summary>A fake camera device: produces numbered frames at a fixed pace and can be told to stop delivering.</summary>
public sealed class ScriptedVideoSource : IVideoSource
{
    private readonly int _frameIntervalMs;
    private readonly int _width;
    private readonly int _height;
    private int _next;
    private volatile bool _unplugged;

    public ScriptedVideoSource(int frameIntervalMs = 2, int width = 8, int height = 6)
    {
        _frameIntervalMs = frameIntervalMs;
        _width = width;
        _height = height;
    }

    public bool IsDisposed { get; private set; }

    public int FramesRead => Volatile.Read(ref _next);

    public void Unplug() => _unplugged = true;

    public bool TryRead(out ImageData? frame)
    {
        Thread.Sleep(_frameIntervalMs);
        if (_unplugged)
        {
            frame = null;
            return false;
        }

        frame = TestFrames.Create(Interlocked.Increment(ref _next) - 1, _width, _height);
        return true;
    }

    public void Dispose() => IsDisposed = true;
}

public sealed class ScriptedVideoSourceFactory : IVideoSourceFactory
{
    private readonly Func<int, ScriptedVideoSource> _create;

    public ScriptedVideoSourceFactory(Func<int, ScriptedVideoSource>? create = null)
    {
        _create = create ?? (_ => new ScriptedVideoSource());
    }

    public List<ScriptedVideoSource> Opened { get; } = [];

    public bool FailToOpen { get; set; }

    public IVideoSource Open(WebcamOptions options)
    {
        if (FailToOpen)
        {
            throw new CameraException("Simulated: device not found.");
        }

        var source = _create(Opened.Count);
        Opened.Add(source);
        return source;
    }
}
