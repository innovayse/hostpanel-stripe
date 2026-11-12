namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>
/// The state Stripe reports for a PaymentIntent or a SetupIntent in its <c>status</c> member. The two share their
/// words; a SetupIntent never reaches <see cref="RequiresCapture"/>.
/// </summary>
internal enum StripeIntentStatus
{
    /// <summary>No usable method yet, or the last attempt failed; <c>last_payment_error</c> says why.</summary>
    RequiresPaymentMethod = 1,

    /// <summary>A method is set and the intent waits to be confirmed.</summary>
    RequiresConfirmation = 2,

    /// <summary>The payer must authenticate; <c>next_action</c> says how.</summary>
    RequiresAction = 3,

    /// <summary>Stripe accepted the intent and has not settled it.</summary>
    Processing = 4,

    /// <summary>The amount is authorised but not captured, so no money is taken.</summary>
    RequiresCapture = 5,

    /// <summary>The intent was cancelled; no money will be taken through it.</summary>
    Canceled = 6,

    /// <summary>The money is taken, or the method is stored.</summary>
    Succeeded = 7,

    /// <summary>A value this plugin does not know; it is never read as succeeded.</summary>
    Unknown = 8,
}
