using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads Stripe's Checkout Session JSON into the domain's <see cref="StripeCheckoutSession"/>.</summary>
internal static class StripeCheckoutSessionReader
{
    /// <summary>Stripe's <c>status</c> text for an open session.</summary>
    private const string OpenText = "open";

    /// <summary>Stripe's <c>status</c> text for a finished session.</summary>
    private const string CompleteText = "complete";

    /// <summary>Stripe's <c>status</c> text for a lapsed session.</summary>
    private const string ExpiredText = "expired";

    /// <summary>Stripe's <c>payment_status</c> text for a paid session.</summary>
    private const string PaidText = "paid";

    /// <summary>Stripe's <c>payment_status</c> text for an unpaid session.</summary>
    private const string UnpaidText = "unpaid";

    /// <summary>Stripe's <c>payment_status</c> text for a session with nothing to pay.</summary>
    private const string NoPaymentRequiredText = "no_payment_required";

    /// <summary>Stripe's <c>status</c> text for a dispute decided against the merchant.</summary>
    private const string LostText = "lost";

    /// <summary>Reads a session out of a Stripe response body.</summary>
    /// <param name="element">The response object.</param>
    /// <returns>The session.</returns>
    /// <exception cref="JsonException">The object has no <c>id</c>, so it is not a session.</exception>
    public static StripeCheckoutSession FromJson(JsonElement element)
    {
        var id = StripeJson.RequiredId(element);

        // The payment intent is an id, or an object when the read expanded it to see the charge and its dispute.
        var intent = StripeJson.Object(element, StripeFields.PaymentIntent);
        var intentId = intent.ValueKind == JsonValueKind.Object
            ? StripeJson.String(intent, StripeFields.Id)
            : StripeJson.String(element, StripeFields.PaymentIntent);
        var dispute = StripeJson.Object(StripeJson.Object(intent, StripeFields.LatestCharge), StripeFields.Dispute);
        return new StripeCheckoutSession(
            id,
            StripeJson.String(element, StripeFields.Url),
            ParseStatus(StripeJson.String(element, StripeFields.Status)),
            ParsePaymentStatus(StripeJson.String(element, StripeFields.PaymentStatus)),
            intentId,
            StripeJson.Long(element, StripeFields.AmountTotal),
            StripeJson.String(element, StripeFields.Currency),
            string.Equals(StripeJson.String(dispute, StripeFields.Status), LostText, StringComparison.Ordinal),
            ReadFailure(StripeJson.Object(intent, StripeFields.LastPaymentError)));
    }

    /// <summary>Reads the error of the last attempt on a payment intent.</summary>
    /// <param name="error">The <c>last_payment_error</c> object, or an undefined element when there is none.</param>
    /// <returns>The failure, or <see langword="null"/> when the intent has no error.</returns>
    private static StripeAttemptFailure? ReadFailure(JsonElement error)
    {
        return error.ValueKind == JsonValueKind.Object
            ? new StripeAttemptFailure(
                StripeErrorCodes.Read(StripeJson.String(error, StripeFields.Code)),
                StripeErrorCodes.Read(StripeJson.String(error, StripeFields.DeclineCode)))
            : null;
    }

    /// <summary>Maps Stripe's <c>status</c> text to the enum.</summary>
    /// <param name="value">The text, or null.</param>
    /// <returns>The state, or <see cref="StripeCheckoutStatus.Unknown"/>.</returns>
    internal static StripeCheckoutStatus ParseStatus(string? value) => value switch
    {
        OpenText => StripeCheckoutStatus.Open,
        CompleteText => StripeCheckoutStatus.Complete,
        ExpiredText => StripeCheckoutStatus.Expired,
        _ => StripeCheckoutStatus.Unknown,
    };

    /// <summary>Maps Stripe's <c>payment_status</c> text to the enum.</summary>
    /// <param name="value">The text, or null.</param>
    /// <returns>The state, or <see cref="StripePaymentStatus.Unknown"/>.</returns>
    internal static StripePaymentStatus ParsePaymentStatus(string? value) => value switch
    {
        PaidText => StripePaymentStatus.Paid,
        UnpaidText => StripePaymentStatus.Unpaid,
        NoPaymentRequiredText => StripePaymentStatus.NoPaymentRequired,
        _ => StripePaymentStatus.Unknown,
    };
}
