using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>The members of a Stripe PaymentIntent the plugin reads.</summary>
/// <param name="Id">
/// The PaymentIntent id (<c>pi_...</c>); the plugin hands it to the host as the transaction id.
/// </param>
/// <param name="Status">Where the intent stands.</param>
/// <param name="AmountReceived">The amount Stripe took, in Stripe's units; null when Stripe did not report it.</param>
/// <param name="Currency">The currency as a lower-case alpha code; null when Stripe did not report it.</param>
/// <param name="CustomerId">The customer the intent was made for; null when it has none.</param>
/// <param name="ChargeKey">
/// The host's idempotency key the plugin stored in the intent's metadata; null when none.
/// </param>
/// <param name="Error">
/// The reason the last attempt did not go through, or <see cref="StripePaymentError.None"/>.
/// </param>
/// <param name="ErrorCode">
/// Stripe's error code behind <paramref name="Error"/> when it is a plain word; otherwise null.
/// </param>
/// <param name="ActionUrl">Where the payer authenticates, while the intent waits for that; otherwise null.</param>
internal sealed record StripePaymentIntent(
    string Id,
    StripeIntentStatus Status,
    long? AmountReceived,
    string? Currency,
    string? CustomerId,
    string? ChargeKey,
    StripePaymentError Error,
    string? ErrorCode,
    string? ActionUrl);
