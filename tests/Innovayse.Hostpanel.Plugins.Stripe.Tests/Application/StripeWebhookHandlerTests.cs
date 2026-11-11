using System.Text;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Application;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary><see cref="StripeWebhookHandler"/>: events are read only after the signature is valid, and reduced to what a payment needs.</summary>
public sealed class StripeWebhookHandlerTests
{
    /// <summary>A webhook secret used only by these tests.</summary>
    private const string Secret = "whsec_test_secret";

    /// <summary>The instant the handler's clock reads.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Builds a handler with a fixed clock.</summary>
    /// <returns>The handler.</returns>
    private static StripeWebhookHandler CreateHandler()
    {
        return new StripeWebhookHandler(Secret, new StripeEventReader(), new FixedTimeProvider(Now));
    }

    /// <summary>Signs a body now and hands it to the handler.</summary>
    /// <param name="body">The event JSON.</param>
    /// <returns>The outcome.</returns>
    private static StripeWebhookOutcome Receive(string body)
    {
        return CreateHandler().Handle(Encoding.UTF8.GetBytes(body), StripeWebhookSignatureTests.HeaderFor(body, Now));
    }

    /// <summary>A paid Checkout Session event yields the session, order, amount in ISO minor units and numeric currency.</summary>
    [Fact]
    public void Handle_ReadsAPaidSession()
    {
        var outcome = Receive(
            """{"id":"evt_1","type":"checkout.session.completed","data":{"object":{"id":"cs_1","payment_status":"paid","payment_intent":"pi_1","client_reference_id":"INV7-1","amount_total":150000,"currency":"isk"}}}""");

        outcome.Verdict.Should().Be(StripeSignatureVerdict.Valid);
        outcome.Kind.Should().Be(StripeEventKind.SessionPaid);
        outcome.Should().BeEquivalentTo(new
        {
            EventId = "evt_1",
            SessionId = "cs_1",
            PaymentIntentId = "pi_1",
            OrderNumber = "INV7-1",
            AmountMinor = 1500L,
            Currency = "352",
        });
    }

    /// <summary>An ISK amount that is not a whole multiple of 100 is reported with no amount, never rounded, so the host cannot credit it.</summary>
    [Fact]
    public void Handle_ReadsNoAmountForAnIskAmountThatIsNotAMultipleOf100()
    {
        var outcome = Receive(
            """{"id":"evt_3","type":"checkout.session.completed","data":{"object":{"id":"cs_1","payment_status":"paid","payment_intent":"pi_1","client_reference_id":"INV7-1","amount_total":150050,"currency":"isk"}}}""");

        outcome.Kind.Should().Be(StripeEventKind.SessionPaid);
        outcome.AmountMinor.Should().BeNull();
        outcome.Currency.Should().Be("352");
    }

    /// <summary>A refunded ISK amount that is not a whole multiple of 100 is reported with no amount, never rounded.</summary>
    [Fact]
    public void Handle_ReadsNoRefundedAmountForAnIskAmountThatIsNotAMultipleOf100()
    {
        var outcome = Receive(
            """{"id":"evt_4","type":"charge.refunded","data":{"object":{"payment_intent":"pi_1","amount_refunded":150050,"currency":"isk"}}}""");

        outcome.Kind.Should().Be(StripeEventKind.ChargeRefunded);
        outcome.AmountMinor.Should().BeNull();
    }

    /// <summary>A completed session whose money is still on its way is pending, not paid.</summary>
    [Fact]
    public void Handle_ReadsACompletedButUnpaidSessionAsPending()
    {
        var outcome = Receive(
            """{"id":"evt_2","type":"checkout.session.completed","data":{"object":{"id":"cs_1","payment_status":"unpaid"}}}""");

        outcome.Kind.Should().Be(StripeEventKind.SessionPending);
    }

    /// <summary>The delayed outcomes and expiry each map to their own kind.</summary>
    /// <param name="type">Stripe's event type.</param>
    /// <param name="expectedName">The name of the kind the plugin reads it as; a name, because the enum is internal and a public test cannot take it as a parameter.</param>
    [Theory]
    [InlineData("checkout.session.async_payment_succeeded", nameof(StripeEventKind.SessionPaid))]
    [InlineData("checkout.session.async_payment_failed", nameof(StripeEventKind.SessionPaymentFailed))]
    [InlineData("checkout.session.expired", nameof(StripeEventKind.SessionExpired))]
    public void Handle_MapsTheOtherSessionEvents(string type, string expectedName)
    {
        var outcome = Receive("""{"id":"evt_3","type":"TYPE","data":{"object":{"id":"cs_9"}}}""".Replace("TYPE", type));

        outcome.Kind.Should().Be(Enum.Parse<StripeEventKind>(expectedName));
        outcome.SessionId.Should().Be("cs_9");
    }

    /// <summary>A refunded charge reports the payment intent and the total refunded so far.</summary>
    [Fact]
    public void Handle_ReadsARefundedCharge()
    {
        var outcome = Receive(
            """{"id":"evt_4","type":"charge.refunded","data":{"object":{"id":"ch_1","payment_intent":"pi_1","amount_refunded":500,"currency":"usd"}}}""");

        outcome.Kind.Should().Be(StripeEventKind.ChargeRefunded);
        outcome.SessionId.Should().BeNull();
        outcome.PaymentIntentId.Should().Be("pi_1");
        outcome.AmountMinor.Should().Be(500);
        outcome.Currency.Should().Be("840");
    }

    /// <summary>An event type the plugin does not act on is verified but ignored, keeping its id.</summary>
    [Fact]
    public void Handle_IgnoresAnUnrelatedEventType()
    {
        var outcome = Receive("""{"id":"evt_5","type":"customer.created","data":{"object":{"id":"cus_1"}}}""");

        outcome.Verdict.Should().Be(StripeSignatureVerdict.Valid);
        outcome.Kind.Should().Be(StripeEventKind.Ignored);
        outcome.EventId.Should().Be("evt_5");
    }

    /// <summary>A signed body that is not JSON is ignored instead of raising.</summary>
    [Fact]
    public void Handle_IgnoresASignedBodyThatIsNotJson()
    {
        var outcome = Receive("not json at all");

        outcome.Verdict.Should().Be(StripeSignatureVerdict.Valid);
        outcome.Kind.Should().Be(StripeEventKind.Ignored);
    }

    /// <summary>A request that fails verification yields no payment data, even when its body claims a paid session.</summary>
    [Fact]
    public void Handle_ReadsNothingFromAnUnverifiedBody()
    {
        const string body = """{"id":"evt_6","type":"checkout.session.completed","data":{"object":{"id":"cs_1","payment_status":"paid","amount_total":100,"currency":"usd"}}}""";
        var forged = StripeWebhookSignatureTests.HeaderFor(body, Now, "whsec_attacker");

        var outcome = CreateHandler().Handle(Encoding.UTF8.GetBytes(body), forged);

        outcome.Verdict.Should().Be(StripeSignatureVerdict.Mismatch);
        outcome.Kind.Should().Be(StripeEventKind.Ignored);
        outcome.Should().BeEquivalentTo(StripeWebhookOutcome.Refused(StripeSignatureVerdict.Mismatch));
    }

    /// <summary>A request with no header is refused as missing.</summary>
    [Fact]
    public void Handle_RefusesARequestWithoutAHeader()
    {
        var outcome = CreateHandler().Handle(Encoding.UTF8.GetBytes("{}"), null);

        outcome.Verdict.Should().Be(StripeSignatureVerdict.Missing);
    }

    /// <summary>A handler cannot be built without a secret, so an unconfigured plugin never accepts an unsigned event.</summary>
    /// <param name="secret">The secret passed in.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Constructor_RefusesAMissingSecret(string? secret)
    {
        var act = () => new StripeWebhookHandler(secret!, new StripeEventReader());

        act.Should().Throw<ArgumentException>();
    }
}
