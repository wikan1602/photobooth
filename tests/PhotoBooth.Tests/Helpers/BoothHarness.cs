using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Session;
using PhotoBooth.Infrastructure.Fakes;

namespace PhotoBooth.Tests.Helpers;

/// <summary>A controller wired to fake devices and manual time, with helpers to reach each state quickly.</summary>
public sealed class BoothHarness : IDisposable
{
    public BoothHarness(BoothSettings? settings = null)
    {
        Settings = settings ?? new BoothSettings
        {
            ShotCount = 3,
            CountdownSeconds = 0,
            PrintRetries = 2,
            PrintRetryDelaySeconds = 0,
            InactivityTimeoutSeconds = 60,
            ThankYouSeconds = 8,
            CaptureTimeoutSeconds = 15,
            PrintTimeoutSeconds = 30,
        };

        Controller = new SessionController(
            Camera, Printer, Payments, Renderer, Settings, Time, NullLogger<SessionController>.Instance);
        Controller.StateChanged += (_, e) => Transitions.Add(e);
        Controller.SessionEnded += (_, s) => Summaries.Add(s);
    }

    public BoothSettings Settings { get; }

    public ManualTimeProvider Time { get; } = new();

    public FakeCameraProvider Camera { get; } = new();

    public FakePrinterService Printer { get; } = new();

    public MockPaymentProvider Payments { get; } = new();

    public FakeStripRenderer Renderer { get; } = new();

    public SessionController Controller { get; }

    public List<StateChangedEventArgs> Transitions { get; } = [];

    public List<SessionSummary> Summaries { get; } = [];

    public SessionState State => Controller.State;

    public async Task ToAwaitingPaymentAsync()
    {
        Assert.True(await Controller.StartSessionAsync());
        Assert.Equal(SessionState.AwaitingPayment, State);
    }

    public async Task ToReviewAsync()
    {
        await ToAwaitingPaymentAsync();
        var result = await Controller.ConfirmPaymentAsync(null);
        Assert.Equal(Core.Abstractions.PaymentStatus.Confirmed, result.Status);
        Assert.Equal(SessionState.Review, State);
    }

    public async Task ToChooseAsync()
    {
        await ToReviewAsync();
        Assert.True(Controller.AcceptReview());
        Assert.Equal(SessionState.ChooseTemplateAndFilter, State);
    }

    public async Task ToPreviewAsync(StripSelection? selection = null)
    {
        await ToChooseAsync();
        Assert.True(await Controller.SelectAsync(selection ?? new StripSelection("classic", FilterType.Sepia)));
        Assert.Equal(SessionState.Preview, State);
    }

    public void Dispose() => Controller.Dispose();
}
