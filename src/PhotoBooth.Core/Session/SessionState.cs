namespace PhotoBooth.Core.Session;

public enum SessionState
{
    Idle,
    AwaitingPayment,
    Capturing,
    Review,
    ChooseTemplateAndFilter,
    Preview,
    Printing,
    ThankYou,
}

public enum SessionTrigger
{
    // Happy path
    StartRequested,
    PaymentConfirmed,
    CaptureCompleted,
    RetakeRequested,
    ReviewAccepted,
    SelectionConfirmed,
    BackToSelection,
    PrintRequested,
    PrintSucceeded,
    ThankYouElapsed,

    // Exits back to Idle
    Cancel,
    InactivityTimeout,
    CameraDisconnected,
    PrinterError,
    UnhandledError,
}
