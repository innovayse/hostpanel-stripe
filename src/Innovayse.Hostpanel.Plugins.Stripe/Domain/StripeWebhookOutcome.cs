using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>What <c>StripeWebhookHandler</c> made of a webhook request.</summary>
/// <param name="Verdict">The signature check result; every other member is meaningful only when this is <see cref="StripeSignatureVerdict.Valid"/>.</param>
/// <param name="Kind">What the event means for a payment.</param>
/// <param name="EventId">Stripe's event id (<c>evt_...</c>); a repeated delivery carries the same id, so it is the idempotency key for the consumer.</param>
/// <param name="SessionId">The Checkout Session id, which is the gateway order id the host stored; null for a refund event.</param>
/// <param name="PaymentIntentId">The payment intent the event concerns, when the event names one.</param>
/// <param name="OrderNumber">The merchant order number sent as <c>client_reference_id</c>, when the event carries one.</param>
/// <param name="AmountMinor">The amount in ISO 4217 minor units: the session total, or for a refund the total refunded so far.</param>
/// <param name="Currency">ISO 4217 numeric code of the amount's currency; null when unknown.</param>
internal sealed record StripeWebhookOutcome(
    StripeSignatureVerdict Verdict,
    StripeEventKind Kind,
    string? EventId,
    string? SessionId,
    string? PaymentIntentId,
    string? OrderNumber,
    long? AmountMinor,
    string? Currency)
{
    /// <summary>Builds the outcome of a request that was not verified, which carries nothing from its body.</summary>
    /// <param name="verdict">Why the request was refused.</param>
    /// <returns>An outcome of kind <see cref="StripeEventKind.Ignored"/> with no payment data.</returns>
    public static StripeWebhookOutcome Refused(StripeSignatureVerdict verdict)
    {
        return new StripeWebhookOutcome(verdict, StripeEventKind.Ignored, null, null, null, null, null, null);
    }
}
