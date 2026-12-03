namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>Where a Stripe refund stands, from the <c>status</c> member of the refund.</summary>
internal enum StripeRefundStatus
{
    /// <summary>The refund is on its way and Stripe has not finished it (<c>pending</c>).</summary>
    Pending = 1,

    /// <summary>The refund waits for the payer to give bank details (<c>requires_action</c>).</summary>
    RequiresAction = 2,

    /// <summary>The refund went through (<c>succeeded</c>).</summary>
    Succeeded = 3,

    /// <summary>The refund failed after Stripe accepted it (<c>failed</c>).</summary>
    Failed = 4,

    /// <summary>The refund was cancelled (<c>canceled</c>).</summary>
    Canceled = 5,

    /// <summary>Stripe sent a status the plugin does not know, or none.</summary>
    Unknown = 6,
}
