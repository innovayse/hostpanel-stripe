namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>How hard a Checkout payment by card asks the payer to authenticate with the issuer.</summary>
internal enum StripeThreeDSecure
{
    /// <summary>Stripe decides, from the risk of the payment and the rules of the card network. This is Stripe's own default.</summary>
    Automatic = 1,

    /// <summary>Stripe asks for authentication on every card that supports it, which shifts liability for fraud to the issuer.</summary>
    Any = 2,
}
