namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>What a verified webhook event means for a payment, reduced to the cases the plugin acts on.</summary>
internal enum StripeEventKind
{
    /// <summary>The event is of a type the plugin does not act on, or was not verified.</summary>
    Ignored = 1,

    /// <summary>A Checkout Session was paid (immediately, or after a delayed method settled).</summary>
    SessionPaid = 2,

    /// <summary>A Checkout Session finished but the money has not arrived yet (a delayed payment method).</summary>
    SessionPending = 3,

    /// <summary>A delayed payment of a Checkout Session failed.</summary>
    SessionPaymentFailed = 4,

    /// <summary>A Checkout Session lapsed unpaid.</summary>
    SessionExpired = 5,

    /// <summary>A charge was refunded, fully or in part, possibly from the Stripe dashboard.</summary>
    ChargeRefunded = 6,
}
