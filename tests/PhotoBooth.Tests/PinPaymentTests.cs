using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Security;
using PhotoBooth.Core.Session;
using PhotoBooth.Infrastructure.Fakes;
using PhotoBooth.Infrastructure.Payments;
using PhotoBooth.Infrastructure.Security;
using PhotoBooth.Tests.Helpers;

namespace PhotoBooth.Tests;

public class ManualPinPaymentProviderTests
{
    private static async Task<PaymentRequest> RequestAsync(ManualPinPaymentProvider provider) =>
        await provider.RequestPaymentAsync(25_000, "IDR");

    [Fact]
    public async Task A_payment_request_carries_the_amount_and_a_unique_readable_id()
    {
        var provider = new ManualPinPaymentProvider(new PinFixture().Service, new ManualTimeProvider());

        var first = await RequestAsync(provider);
        var second = await RequestAsync(provider);

        Assert.Equal(25_000, first.AmountMinor);
        Assert.Equal("IDR", first.CurrencyCode);
        Assert.Matches(new Regex(@"^PAY-\d{8}-\d{6}-[0-9A-F]{6}$"), first.PaymentId);
        Assert.NotEqual(first.PaymentId, second.PaymentId);
    }

    [Fact]
    public async Task The_operator_pin_confirms_the_payment()
    {
        var provider = new ManualPinPaymentProvider(new PinFixture().Service, new ManualTimeProvider());

        var result = await provider.ConfirmPaymentAsync(await RequestAsync(provider), PinFixture.Pin);

        Assert.Equal(PaymentStatus.Confirmed, result.Status);
    }

    [Fact]
    public async Task A_wrong_pin_declines_and_says_how_many_attempts_are_left()
    {
        var provider = new ManualPinPaymentProvider(new PinFixture().Service, new ManualTimeProvider());
        var request = await RequestAsync(provider);

        var first = await provider.ConfirmPaymentAsync(request, "0000");
        for (var i = 0; i < 3; i++)
        {
            await provider.ConfirmPaymentAsync(request, "0000");
        }

        var last = await provider.ConfirmPaymentAsync(request, "1111"); // 5th wrong guess

        Assert.Equal(PaymentStatus.Declined, first.Status);
        Assert.Equal("Wrong PIN. 4 attempts left.", first.Message);
        Assert.Equal(PaymentStatus.Declined, last.Status);
        Assert.StartsWith("Too many wrong PINs. Try again in 30 s", last.Message);
    }

    [Fact]
    public async Task The_last_attempt_is_worded_in_the_singular()
    {
        var fixture = new PinFixture(policy: new PinLockoutPolicy { MaxFailedAttempts = 2 });
        var provider = new ManualPinPaymentProvider(fixture.Service, fixture.Time);

        var result = await provider.ConfirmPaymentAsync(await RequestAsync(provider), "0000");

        Assert.Equal("Wrong PIN. 1 attempt left.", result.Message);
    }

    [Fact]
    public async Task An_empty_entry_is_declined_without_using_up_an_attempt()
    {
        var provider = new ManualPinPaymentProvider(new PinFixture().Service, new ManualTimeProvider());
        var request = await RequestAsync(provider);

        for (var i = 0; i < 10; i++)
        {
            var result = await provider.ConfirmPaymentAsync(request, i % 2 == 0 ? null : string.Empty);
            Assert.Equal(PaymentStatus.Declined, result.Status);
        }

        Assert.Equal(PaymentStatus.Confirmed, (await provider.ConfirmPaymentAsync(request, PinFixture.Pin)).Status);
    }

    [Fact]
    public async Task Without_a_configured_pin_nothing_can_be_confirmed()
    {
        var provider = new ManualPinPaymentProvider(new PinFixture(configured: false).Service, new ManualTimeProvider());

        var result = await provider.ConfirmPaymentAsync(await RequestAsync(provider), "4821");

        Assert.Equal(PaymentStatus.Declined, result.Status);
        Assert.Contains("No operator PIN", result.Message);
    }
}

/// <summary>The PIN provider together with the real controller: what happens to a session around a wrong PIN.</summary>
public sealed class PinPaymentFlowTests : IDisposable
{
    private readonly PinFixture _pins = new();
    private readonly SessionController _controller;
    private readonly List<SessionSummary> _summaries = [];

    public PinPaymentFlowTests()
    {
        _controller = new SessionController(
            new FakeCameraProvider(),
            new FakePrinterService(),
            new ManualPinPaymentProvider(_pins.Service, _pins.Time),
            new FakeStripRenderer(),
            new BoothSettings { ShotCount = 3, CountdownSeconds = 0, PrintRetryDelaySeconds = 0, InactivityTimeoutSeconds = 60 },
            _pins.Time,
            NullLogger<SessionController>.Instance);
        _controller.SessionEnded += (_, s) => _summaries.Add(s);
    }

    public void Dispose() => _controller.Dispose();

    [Fact]
    public async Task A_wrong_pin_leaves_the_session_waiting_for_payment()
    {
        Assert.True(await _controller.StartSessionAsync());

        var result = await _controller.ConfirmPaymentAsync("0000");

        Assert.Equal(PaymentStatus.Declined, result.Status);
        Assert.Equal(SessionState.AwaitingPayment, _controller.State);
        Assert.Empty(_summaries);
    }

    [Fact]
    public async Task The_right_pin_after_a_wrong_one_starts_the_photos_and_marks_the_session_paid()
    {
        await _controller.StartSessionAsync();
        await _controller.ConfirmPaymentAsync("0000");

        var result = await _controller.ConfirmPaymentAsync(PinFixture.Pin);

        Assert.Equal(PaymentStatus.Confirmed, result.Status);
        Assert.Equal(SessionState.Review, _controller.State);
        Assert.True(_controller.Cancel());
        Assert.True(_summaries.Single().Paid);
    }

    [Fact]
    public async Task A_guest_who_walks_away_is_timed_out_unpaid()
    {
        await _controller.StartSessionAsync();
        await _controller.ConfirmPaymentAsync("0000");

        _pins.Time.Advance(TimeSpan.FromSeconds(61));

        Assert.Equal(SessionState.Idle, _controller.State);
        var summary = Assert.Single(_summaries);
        Assert.Equal(SessionOutcome.InactivityTimeout, summary.Outcome);
        Assert.False(summary.Paid);
    }

    [Fact]
    public async Task The_lockout_survives_the_end_of_the_session_so_starting_over_does_not_reset_it()
    {
        await _controller.StartSessionAsync();
        for (var i = 0; i < 5; i++)
        {
            await _controller.ConfirmPaymentAsync("0000");
        }

        _controller.Cancel();
        await _controller.StartSessionAsync();
        var result = await _controller.ConfirmPaymentAsync(PinFixture.Pin);

        Assert.Equal(PaymentStatus.Declined, result.Status);
        Assert.Contains("Too many wrong PINs", result.Message);
        Assert.Equal(SessionState.AwaitingPayment, _controller.State);
    }
}

public class FilePinStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string PinPath => Path.Combine(_folder.Path, "data", "operator-pin.json");

    [Fact]
    public async Task A_missing_file_means_no_pin_yet()
    {
        Assert.Null(await new FilePinStore(PinPath).LoadAsync());
    }

    [Fact]
    public async Task A_saved_credential_comes_back_unchanged_and_the_folder_is_created()
    {
        var credential = new PinHasher(iterations: 4).Hash("4821");
        var store = new FilePinStore(PinPath);

        await store.SaveAsync(credential);
        var loaded = await new FilePinStore(PinPath).LoadAsync();

        Assert.NotNull(loaded);
        Assert.Equal(credential.Algorithm, loaded.Algorithm);
        Assert.Equal(credential.Iterations, loaded.Iterations);
        Assert.Equal(credential.Salt, loaded.Salt);
        Assert.Equal(credential.Hash, loaded.Hash);
        Assert.True(new PinHasher().Verify("4821", loaded));
    }

    [Fact]
    public async Task Saving_leaves_no_temporary_file_and_replaces_an_older_credential()
    {
        var hasher = new PinHasher(iterations: 4);
        var store = new FilePinStore(PinPath);

        await store.SaveAsync(hasher.Hash("1111"));
        await store.SaveAsync(hasher.Hash("2222"));

        Assert.Equal([PinPath], Directory.GetFiles(Path.GetDirectoryName(PinPath)!));
        Assert.True(hasher.Verify("2222", (await store.LoadAsync())!));
    }

    [Fact]
    public async Task The_file_never_contains_the_pin_itself()
    {
        var service = new OperatorPinService(new FilePinStore(PinPath), new ManualTimeProvider(), null, new PinHasher(iterations: 4));

        await service.SetInitialPinAsync("73915");

        Assert.DoesNotContain("73915", await File.ReadAllTextAsync(PinPath));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("""{"Version":2,"Algorithm":"PBKDF2-SHA256","Iterations":4,"Salt":"AAECAwQFBgcICQoLDA0ODw==","Hash":"AAECAwQFBgcICQoLDA0ODw=="}""")]
    [InlineData("""{"Version":1,"Algorithm":"PBKDF2-SHA256","Iterations":4,"Salt":"%%%","Hash":"AAECAwQFBgcICQoLDA0ODw=="}""")]
    [InlineData("""{"Version":1,"Algorithm":"PBKDF2-SHA256","Iterations":0,"Salt":"AAECAwQFBgcICQoLDA0ODw==","Hash":"AAECAwQFBgcICQoLDA0ODw=="}""")]
    public async Task A_damaged_file_is_an_error_and_never_reads_as_no_pin(string content)
    {
        _folder.Write(Path.Combine("data", "operator-pin.json"), content);

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => new FilePinStore(PinPath).LoadAsync());

        Assert.Contains("Delete it to set a new PIN", failure.Message);
    }
}
