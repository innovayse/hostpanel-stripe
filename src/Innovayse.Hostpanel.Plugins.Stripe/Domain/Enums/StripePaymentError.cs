namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>
/// What a payment attempt that did not go through means for the charge, decided from <c>error.code</c> and
/// <c>error.decline_code</c> of a refused call or <c>last_payment_error</c> of an intent through the documented codes
/// in <see cref="StripeRefusalCodes"/>. A code outside those tables is never read as a refusal.
/// </summary>
internal enum StripePaymentError
{
    /// <summary>Stripe states no error.</summary>
    None = 1,

    /// <summary>
    /// The issuer wants the payer to authenticate (<c>authentication_required</c> or <c>authentication_not_handled</c>,
    /// as the error code or as the decline code of a declined card), so an off session charge cannot finish.
    /// </summary>
    AuthenticationRequired = 2,

    /// <summary>A refusal Stripe documents as final: the same attempt is never retried.</summary>
    Declined = 3,

    /// <summary>
    /// A failure Stripe documents as passing, for example <c>processing_error</c> or <c>try_again_later</c>: the charge
    /// is not settled either way.
    /// </summary>
    Retryable = 4,

    /// <summary>
    /// An error object with a code the documented tables do not hold, or none: what happened is not known, so it is
    /// neither a refusal nor a success.
    /// </summary>
    Unrecognized = 5,
}
