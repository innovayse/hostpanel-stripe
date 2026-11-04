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

    /// <summary>Reads a session out of a Stripe response body.</summary>
    /// <param name="element">The response object.</param>
    /// <returns>The session.</returns>
    /// <exception cref="JsonException">The object has no <c>id</c>, so it is not a session.</exception>
    public static StripeCheckoutSession FromJson(JsonElement element)
    {
        var id = StripeJson.String(element, StripeFields.Id) ?? throw new JsonException("The Stripe response has no id.");
        return new StripeCheckoutSession(
            id,
            StripeJson.String(element, StripeFields.Url),
            ParseStatus(StripeJson.String(element, StripeFields.Status)),
            ParsePaymentStatus(StripeJson.String(element, StripeFields.PaymentStatus)),
            StripeJson.String(element, StripeFields.PaymentIntent),
            StripeJson.Long(element, StripeFields.AmountTotal),
            StripeJson.String(element, StripeFields.Currency));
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
