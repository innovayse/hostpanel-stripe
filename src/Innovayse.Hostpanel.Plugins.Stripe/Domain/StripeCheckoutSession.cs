using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>The members of a Stripe Checkout Session the plugin reads.</summary>
/// <param name="Id">The session id (<c>cs_...</c>); the plugin hands it to the host as the gateway order id.</param>
/// <param name="Url">The hosted payment page address; present while the session is open.</param>
/// <param name="Status">The lifecycle state of the session.</param>
/// <param name="PaymentStatus">Whether the money is taken.</param>
/// <param name="PaymentIntentId">The payment intent (<c>pi_...</c>) created when the payer pays; null before that.</param>
/// <param name="AmountTotal">The amount in Stripe's units; null when Stripe did not report it.</param>
/// <param name="Currency">The currency as a lower-case alpha code; null when Stripe did not report it.</param>
/// <param name="DisputeLost">
/// Whether the payer's dispute of the payment was decided against the merchant, so Stripe took the money back. Only a
/// read that expands the payment's charge can tell; false when it is not known.
/// </param>
/// <param name="Failure">What the last payment attempt on the session failed with, or <see langword="null"/> when none did.</param>
internal sealed record StripeCheckoutSession(
    string Id,
    string? Url,
    StripeCheckoutStatus Status,
    StripePaymentStatus PaymentStatus,
    string? PaymentIntentId,
    long? AmountTotal,
    string? Currency,
    bool DisputeLost = false,
    StripeAttemptFailure? Failure = null);
