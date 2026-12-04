using PhotoBooth.Core.Security;
using PhotoBooth.Tests.Helpers;

namespace PhotoBooth.Tests;

public class PinPolicyTests
{
    [Theory]
    [InlineData("1234")]
    [InlineData("0000")]
    [InlineData("12345678")]
    public void Four_to_eight_digits_are_accepted(string pin)
    {
        Assert.Null(PinPolicy.Validate(pin));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("123456789")]
    [InlineData("12a4")]
    [InlineData("12 34")]
    [InlineData("-1234")]
    [InlineData("١٢٣٤")] // Arabic-Indic digits are digits, but not the ones the pad can type
    public void Everything_else_is_refused_with_a_message(string? pin)
    {
        Assert.False(string.IsNullOrWhiteSpace(PinPolicy.Validate(pin)));
    }
}

public class PinHasherTests
{
    private readonly PinHasher _hasher = new(iterations: 4);

    [Fact]
    public void The_right_pin_verifies_and_a_wrong_one_does_not()
    {
        var credential = _hasher.Hash("4821");

        Assert.True(_hasher.Verify("4821", credential));
        Assert.False(_hasher.Verify("4822", credential));
        Assert.False(_hasher.Verify("", credential));
        Assert.False(_hasher.Verify(null, credential));
    }

    [Fact]
    public void Every_hash_gets_its_own_salt()
    {
        var first = _hasher.Hash("4821");
        var second = _hasher.Hash("4821");

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
        Assert.Equal(PinHasher.SaltBytes, first.Salt.Length);
        Assert.Equal(PinHasher.HashBytes, first.Hash.Length);
    }

    [Fact]
    public void The_credential_does_not_contain_the_pin()
    {
        var credential = _hasher.Hash("4821");

        Assert.DoesNotContain("4821", Convert.ToBase64String(credential.Hash));
        Assert.DoesNotContain("4821", Convert.ToHexString(credential.Hash));
    }

    [Fact]
    public void A_credential_keeps_verifying_with_its_own_cost_even_when_the_default_changes()
    {
        var credential = new PinHasher(iterations: 7).Hash("4821");

        Assert.True(new PinHasher(iterations: 9).Verify("4821", credential));
        Assert.Equal(7, credential.Iterations);
    }

    [Fact]
    public void A_credential_that_looks_tampered_with_never_verifies()
    {
        var good = _hasher.Hash("4821");

        Assert.False(_hasher.Verify("4821", good with { Algorithm = "MD5" }));
        Assert.False(_hasher.Verify("4821", good with { Iterations = 0 }));
        Assert.False(_hasher.Verify("4821", good with { Salt = [1, 2, 3] }));
        Assert.False(_hasher.Verify("4821", good with { Hash = [] }));
    }

    [Fact]
    public void An_absurd_iteration_count_is_refused_instead_of_freezing_the_kiosk()
    {
        var good = _hasher.Hash("4821");

        Assert.False(_hasher.Verify("4821", good with { Iterations = int.MaxValue }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PinHasher(iterations: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PinHasher(iterations: int.MaxValue));
    }
}

public class OperatorPinServiceTests
{
    [Fact]
    public async Task Before_the_first_setup_nothing_is_configured_and_nothing_verifies()
    {
        var fixture = new PinFixture(configured: false);

        Assert.False(await fixture.Service.IsConfiguredAsync());
        Assert.Equal(PinCheckStatus.NotConfigured, (await fixture.Service.VerifyAsync("4821")).Status);
    }

    [Fact]
    public async Task Setting_the_pin_saves_a_hash_and_the_pin_then_verifies()
    {
        var fixture = new PinFixture(configured: false);

        await fixture.Service.SetInitialPinAsync("73915");

        Assert.True(await fixture.Service.IsConfiguredAsync());
        Assert.Equal(1, fixture.Store.Saves);
        Assert.NotNull(fixture.Store.Credential);
        Assert.Equal(PinCheckStatus.Accepted, (await fixture.Service.VerifyAsync("73915")).Status);
        Assert.Equal(PinCheckStatus.Rejected, (await fixture.Service.VerifyAsync("73916")).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("abcd")]
    public async Task A_pin_that_breaks_the_policy_is_not_saved(string pin)
    {
        var fixture = new PinFixture(configured: false);

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Service.SetInitialPinAsync(pin));

        Assert.Equal(0, fixture.Store.Saves);
        Assert.False(await fixture.Service.IsConfiguredAsync());
    }

    [Fact]
    public async Task The_pin_cannot_be_replaced_by_setting_it_again()
    {
        var fixture = new PinFixture();

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.SetInitialPinAsync("9999"));

        Assert.Equal(PinCheckStatus.Accepted, (await fixture.Service.VerifyAsync(PinFixture.Pin)).Status);
        Assert.Equal(PinCheckStatus.Rejected, (await fixture.Service.VerifyAsync("9999")).Status);
    }

    [Fact]
    public async Task A_new_service_on_the_same_store_knows_the_pin()
    {
        var fixture = new PinFixture();

        var restarted = new OperatorPinService(fixture.Store, fixture.Time, null, new PinHasher(iterations: 4));

        Assert.True(await restarted.IsConfiguredAsync());
        Assert.Equal(PinCheckStatus.Accepted, (await restarted.VerifyAsync(PinFixture.Pin)).Status);
    }

    [Fact]
    public async Task Each_wrong_pin_reports_how_many_attempts_are_left()
    {
        var fixture = new PinFixture();

        var first = await fixture.Service.VerifyAsync("0000");
        var second = await fixture.Service.VerifyAsync("0000");

        Assert.Equal(PinCheckStatus.Rejected, first.Status);
        Assert.Equal(4, first.AttemptsLeft);
        Assert.Equal(3, second.AttemptsLeft);
    }

    [Fact]
    public async Task Five_wrong_pins_lock_the_pad_and_even_the_right_pin_is_refused_while_locked()
    {
        var fixture = new PinFixture();
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(PinCheckStatus.Rejected, (await fixture.Service.VerifyAsync("0000")).Status);
        }

        var fifth = await fixture.Service.VerifyAsync("0000");
        Assert.Equal(PinCheckStatus.LockedOut, fifth.Status);
        Assert.Equal(TimeSpan.FromSeconds(30), fifth.RetryAfter);

        fixture.Time.Advance(TimeSpan.FromSeconds(10));
        var locked = await fixture.Service.VerifyAsync(PinFixture.Pin);
        Assert.Equal(PinCheckStatus.LockedOut, locked.Status);
        Assert.Equal(TimeSpan.FromSeconds(20), locked.RetryAfter);
    }

    [Fact]
    public async Task The_pad_unlocks_after_the_lockout_and_gives_a_fresh_set_of_attempts()
    {
        var fixture = new PinFixture();
        for (var i = 0; i < 5; i++)
        {
            await fixture.Service.VerifyAsync("0000");
        }

        fixture.Time.Advance(TimeSpan.FromSeconds(31));

        var again = await fixture.Service.VerifyAsync("0000");
        Assert.Equal(PinCheckStatus.Rejected, again.Status);
        Assert.Equal(4, again.AttemptsLeft);
        Assert.Equal(PinCheckStatus.Accepted, (await fixture.Service.VerifyAsync(PinFixture.Pin)).Status);
    }

    [Fact]
    public async Task A_correct_pin_resets_the_count_of_wrong_ones()
    {
        var fixture = new PinFixture();
        for (var i = 0; i < 4; i++)
        {
            await fixture.Service.VerifyAsync("0000");
        }

        Assert.Equal(PinCheckStatus.Accepted, (await fixture.Service.VerifyAsync(PinFixture.Pin)).Status);

        var next = await fixture.Service.VerifyAsync("0000");
        Assert.Equal(PinCheckStatus.Rejected, next.Status);
        Assert.Equal(4, next.AttemptsLeft);
    }

    [Fact]
    public async Task The_lockout_policy_can_be_tuned()
    {
        var fixture = new PinFixture(policy: new PinLockoutPolicy { MaxFailedAttempts = 2, LockoutDuration = TimeSpan.FromMinutes(5) });

        await fixture.Service.VerifyAsync("0000");
        var result = await fixture.Service.VerifyAsync("0000");

        Assert.Equal(PinCheckStatus.LockedOut, result.Status);
        Assert.Equal(TimeSpan.FromMinutes(5), result.RetryAfter);
    }

    [Fact]
    public async Task A_damaged_store_is_reported_not_treated_as_a_missing_pin()
    {
        var store = new InMemoryPinStore { LoadFailure = new InvalidDataException("damaged") };
        var service = new OperatorPinService(store, new ManualTimeProvider(), null, new PinHasher(iterations: 4));

        await Assert.ThrowsAsync<InvalidDataException>(() => service.IsConfiguredAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() => service.VerifyAsync("4821"));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.SetInitialPinAsync("4821"));
    }
}
