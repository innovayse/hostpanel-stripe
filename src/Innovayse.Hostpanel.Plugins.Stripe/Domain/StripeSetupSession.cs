using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>The members of a Stripe Checkout Session in setup mode the plugin reads.</summary>
/// <param name="Id">The session id (<c>cs_...</c>); the plugin hands it to the host as the save session id.</param>
/// <param name="Url">The hosted page address the payer enters the card on; present while the session is open.</param>
/// <param name="Status">The lifecycle state of the session.</param>
/// <param name="CustomerId">The customer the card is saved for; null when Stripe did not report it.</param>
/// <param name="SetupStatus">Where the SetupIntent behind the session stands; unknown while there is none.</param>
/// <param name="Method">The payment method the SetupIntent stored; null until the payer finished.</param>
internal sealed record StripeSetupSession(
    string Id,
    string? Url,
    StripeCheckoutStatus Status,
    string? CustomerId,
    StripeIntentStatus SetupStatus,
    StripePaymentMethod? Method);
