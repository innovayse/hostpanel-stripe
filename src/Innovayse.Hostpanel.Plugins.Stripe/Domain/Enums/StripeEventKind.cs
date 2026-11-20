namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>What a verified webhook event means for a payment, reduced to the cases the plugin acts on or logs.</summary>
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

    /// <summary>A payer disputed a charge with the card issuer; the money is held until the dispute is decided.</summary>
    DisputeCreated = 7,

    /// <summary>A dispute was decided, in the merchant's favour or not.</summary>
    DisputeClosed = 8,

    /// <summary>A refund failed after Stripe accepted it, for example because the payer's bank closed the account.</summary>
    RefundFailed = 9,

    /// <summary>A refund changed state, for example from pending to succeeded.</summary>
    RefundUpdated = 10,

    /// <summary>A payment attempt failed.</summary>
    PaymentFailed = 11,

    /// <summary>A payer finished saving a payment method.</summary>
    SetupSucceeded = 12,

    /// <summary>Saving a payment method failed.</summary>
    SetupFailed = 13,
}
