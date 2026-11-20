using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads the JSON of a verified Stripe webhook event and reduces it to a <see cref="StripeWebhookOutcome"/>.</summary>
internal sealed class StripeEventReader : IStripeEventReader
{
    /// <inheritdoc/>
    public StripeWebhookOutcome Read(ReadOnlySpan<byte> body, StripeSignatureVerdict verdict)
    {
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(body.ToArray());
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Signed by Stripe but not JSON: nothing to act on.
            return new StripeWebhookOutcome(verdict, StripeEventKind.Ignored, null, null, null, null, null, null);
        }

        var eventId = StripeJson.String(root, StripeFields.Id);
        var data = StripeJson.Object(StripeJson.Object(root, StripeFields.Data), StripeFields.Object);
        var type = StripeJson.String(root, StripeFields.Type);

        return type switch
        {
            StripeEventTypes.SessionCompleted => ReadSession(verdict, eventId, data, StripeCheckoutSessionReader.ParsePaymentStatus(StripeJson.String(data, StripeFields.PaymentStatus)) == StripePaymentStatus.Paid
                ? StripeEventKind.SessionPaid
                : StripeEventKind.SessionPending),
            StripeEventTypes.SessionAsyncPaymentSucceeded => ReadSession(verdict, eventId, data, StripeEventKind.SessionPaid),
            StripeEventTypes.SessionAsyncPaymentFailed => ReadSession(verdict, eventId, data, StripeEventKind.SessionPaymentFailed),
            StripeEventTypes.SessionExpired => ReadSession(verdict, eventId, data, StripeEventKind.SessionExpired),
            StripeEventTypes.ChargeRefunded => ReadRefund(verdict, eventId, data),
            StripeEventTypes.DisputeCreated => ReadPaymentObject(verdict, eventId, data, StripeEventKind.DisputeCreated, StripeJson.String(data, StripeFields.PaymentIntent)),
            StripeEventTypes.DisputeClosed => ReadPaymentObject(verdict, eventId, data, StripeEventKind.DisputeClosed, StripeJson.String(data, StripeFields.PaymentIntent)),
            StripeEventTypes.RefundFailed => ReadPaymentObject(verdict, eventId, data, StripeEventKind.RefundFailed, StripeJson.String(data, StripeFields.PaymentIntent)),
            StripeEventTypes.RefundUpdated => ReadPaymentObject(verdict, eventId, data, StripeEventKind.RefundUpdated, StripeJson.String(data, StripeFields.PaymentIntent)),
            StripeEventTypes.PaymentIntentFailed => ReadPaymentObject(verdict, eventId, data, StripeEventKind.PaymentFailed, StripeJson.String(data, StripeFields.Id)),
            StripeEventTypes.SetupIntentSucceeded => new StripeWebhookOutcome(verdict, StripeEventKind.SetupSucceeded, eventId, null, null, null, null, null),
            StripeEventTypes.SetupIntentFailed => new StripeWebhookOutcome(verdict, StripeEventKind.SetupFailed, eventId, null, null, null, null, null),
            _ => new StripeWebhookOutcome(verdict, StripeEventKind.Ignored, eventId, null, null, null, null, null),
        };
    }

    /// <summary>Reads a Checkout Session event.</summary>
    /// <param name="verdict">The verified verdict.</param>
    /// <param name="eventId">Stripe's event id.</param>
    /// <param name="session">The event's <c>data.object</c>.</param>
    /// <param name="kind">What the event means.</param>
    /// <returns>The outcome.</returns>
    private static StripeWebhookOutcome ReadSession(
        StripeSignatureVerdict verdict, string? eventId, JsonElement session, StripeEventKind kind)
    {
        var currency = StripeJson.String(session, StripeFields.Currency);
        var total = StripeJson.Long(session, StripeFields.AmountTotal);
        return new StripeWebhookOutcome(
            verdict,
            kind,
            eventId,
            StripeJson.String(session, StripeFields.Id),
            StripeJson.String(session, StripeFields.PaymentIntent),
            StripeJson.String(session, StripeFields.ClientReferenceId),
            total is { } value && currency is not null ? StripeAmount.ToMinorUnits(value, currency) : null,
            StripeCurrency.TryGetNumeric(currency, out var numeric) ? numeric : null);
    }

    /// <summary>Reads a <c>charge.refunded</c> event.</summary>
    /// <param name="verdict">The verified verdict.</param>
    /// <param name="eventId">Stripe's event id.</param>
    /// <param name="charge">The event's <c>data.object</c>, a charge.</param>
    /// <returns>The outcome.</returns>
    private static StripeWebhookOutcome ReadRefund(StripeSignatureVerdict verdict, string? eventId, JsonElement charge)
    {
        var currency = StripeJson.String(charge, StripeFields.Currency);
        var refunded = StripeJson.Long(charge, StripeFields.AmountRefunded);
        return new StripeWebhookOutcome(
            verdict,
            StripeEventKind.ChargeRefunded,
            eventId,
            null,
            StripeJson.String(charge, StripeFields.PaymentIntent),
            null,
            refunded is { } value && currency is not null ? StripeAmount.ToMinorUnits(value, currency) : null,
            StripeCurrency.TryGetNumeric(currency, out var numeric) ? numeric : null);
    }

    /// <summary>
    /// Reads an event whose object is a dispute, a refund or a PaymentIntent: all three carry an amount and a currency,
    /// and name the payment intent they concern.
    /// </summary>
    /// <param name="verdict">The verified verdict.</param>
    /// <param name="eventId">Stripe's event id.</param>
    /// <param name="payment">The event's <c>data.object</c>.</param>
    /// <param name="kind">What the event means.</param>
    /// <param name="paymentIntentId">The payment intent the object concerns, as the caller read it from the right member.</param>
    /// <returns>The outcome.</returns>
    private static StripeWebhookOutcome ReadPaymentObject(
        StripeSignatureVerdict verdict, string? eventId, JsonElement payment, StripeEventKind kind, string? paymentIntentId)
    {
        var currency = StripeJson.String(payment, StripeFields.Currency);
        var amount = StripeJson.Long(payment, StripeFields.Amount);
        return new StripeWebhookOutcome(
            verdict,
            kind,
            eventId,
            null,
            paymentIntentId,
            null,
            amount is { } value && currency is not null ? StripeAmount.ToMinorUnits(value, currency) : null,
            StripeCurrency.TryGetNumeric(currency, out var numeric) ? numeric : null);
    }
}
