namespace PhotoBooth.Core.Exceptions;

/// <summary>Any camera failure that should return the kiosk to Idle.</summary>
public sealed class CameraException : Exception
{
    public CameraException(string message) : base(message) { }

    public CameraException(string message, Exception? innerException) : base(message, innerException) { }
}

/// <summary>Any printer failure that should be retried and then abandoned.</summary>
public sealed class PrinterException : Exception
{
    public PrinterException(string message) : base(message) { }

    public PrinterException(string message, Exception? innerException) : base(message, innerException) { }
}
