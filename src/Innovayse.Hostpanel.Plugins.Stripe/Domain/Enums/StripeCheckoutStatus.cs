namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>The lifecycle state Stripe reports for a Checkout Session in its <c>status</c> member.</summary>
internal enum StripeCheckoutStatus
{
    /// <summary>The session is open: the payer has not finished, and may still pay.</summary>
    Open = 1,

    /// <summary>The payer finished the session; the payment may still be settling.</summary>
    Complete = 2,

    /// <summary>The session lapsed unpaid, or was cancelled; no money will be taken through it.</summary>
    Expired = 3,

    /// <summary>A value this plugin does not know; it is treated as still pending.</summary>
    Unknown = 4,
}
