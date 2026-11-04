namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>The payment state Stripe reports for a Checkout Session in its <c>payment_status</c> member.</summary>
internal enum StripePaymentStatus
{
    /// <summary>The money is taken.</summary>
    Paid = 1,

    /// <summary>No money is taken yet; a delayed method may still settle.</summary>
    Unpaid = 2,

    /// <summary>The session needed no payment, so no money moved and nothing can be refunded.</summary>
    NoPaymentRequired = 3,

    /// <summary>A value this plugin does not know; it is never read as paid.</summary>
    Unknown = 4,
}
