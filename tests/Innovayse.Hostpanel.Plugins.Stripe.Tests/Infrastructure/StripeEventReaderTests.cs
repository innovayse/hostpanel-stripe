using System.Text;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Infrastructure;

/// <summary>What <see cref="StripeEventReader"/> reads out of the dispute, refund, payment and setup events.</summary>
public sealed class StripeEventReaderTests
{
    /// <summary>Reads a body as a verified event.</summary>
    /// <param name="type">The Stripe event type.</param>
    /// <param name="payload">The <c>data.object</c> of the event.</param>
    /// <returns>The outcome.</returns>
    private static StripeWebhookOutcome Read(string type, string payload)
    {
        var body = "{\"id\":\"evt_5\",\"type\":\"" + type + "\",\"data\":{\"object\":" + payload + "}}";
        return new StripeEventReader().Read(Encoding.UTF8.GetBytes(body), StripeSignatureVerdict.Valid);
    }

    /// <summary>A dispute or a refund names the payment intent it concerns, with the amount in the host's minor units.</summary>
    /// <param name="type">The Stripe event type.</param>
    /// <param name="kind">The name of the expected kind.</param>
    [Theory]
    [InlineData("charge.dispute.created", nameof(StripeEventKind.DisputeCreated))]
    [InlineData("charge.dispute.closed", nameof(StripeEventKind.DisputeClosed))]
    [InlineData("refund.failed", nameof(StripeEventKind.RefundFailed))]
    [InlineData("refund.updated", nameof(StripeEventKind.RefundUpdated))]
    public void Read_ADisputeOrRefund_NamesThePaymentIntentAndTheAmount(string type, string kind)
    {
        var outcome = Read(type, """{"id":"dp_1","payment_intent":"pi_9","amount":1050,"currency":"usd"}""");

        outcome.Kind.Should().Be(Enum.Parse<StripeEventKind>(kind));
        outcome.EventId.Should().Be("evt_5");
        outcome.PaymentIntentId.Should().Be("pi_9");
        outcome.AmountMinor.Should().Be(1050);
        outcome.Currency.Should().Be("840");
        outcome.SessionId.Should().BeNull();
    }

    /// <summary>A failed payment is the payment intent itself, so its own id is the payment intent.</summary>
    [Fact]
    public void Read_AFailedPayment_TakesThePaymentIntentFromItsOwnId()
    {
        var outcome = Read("payment_intent.payment_failed", """{"id":"pi_3","amount":2000,"currency":"eur"}""");

        outcome.Kind.Should().Be(StripeEventKind.PaymentFailed);
        outcome.PaymentIntentId.Should().Be("pi_3");
        outcome.AmountMinor.Should().Be(2000);
        outcome.Currency.Should().Be("978");
    }

    /// <summary>A setup intent event carries only its kind and the event id.</summary>
    /// <param name="type">The Stripe event type.</param>
    /// <param name="kind">The name of the expected kind.</param>
    [Theory]
    [InlineData("setup_intent.succeeded", nameof(StripeEventKind.SetupSucceeded))]
    [InlineData("setup_intent.setup_failed", nameof(StripeEventKind.SetupFailed))]
    public void Read_ASetupIntent_CarriesOnlyItsKind(string type, string kind)
    {
        var outcome = Read(type, """{"id":"seti_1","customer":"cus_1"}""");

        outcome.Kind.Should().Be(Enum.Parse<StripeEventKind>(kind));
        outcome.EventId.Should().Be("evt_5");
        outcome.PaymentIntentId.Should().BeNull();
        outcome.AmountMinor.Should().BeNull();
    }
}
