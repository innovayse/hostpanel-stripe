namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>
/// The reason Stripe gives for a payment attempt that did not go through, read from <c>error.code</c> of a refused
/// call or <c>last_payment_error.code</c> of an intent. Only the two reasons the plugin acts on differently have their
/// own value; any other code is a refusal.
/// </summary>
internal enum StripePaymentError
{
    /// <summary>Stripe states no error.</summary>
    None = 1,

    /// <summary>
    /// The issuer wants the payer to authenticate (<c>authentication_required</c>), so an off session charge cannot
    /// finish.
    /// </summary>
    AuthenticationRequired = 2,

    /// <summary>The issuer declined the card (<c>card_declined</c>).</summary>
    CardDeclined = 3,

    /// <summary>
    /// Stripe or the issuer refused for another reason, for example an expired card or a failed authentication.
    /// </summary>
    OtherRefusal = 4,
}
