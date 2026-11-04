namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>The Stripe webhook event types the plugin acts on; any other type is ignored.</summary>
internal static class StripeEventTypes
{
    /// <summary>A Checkout Session finished; it may be paid, or still waiting for an asynchronous payment.</summary>
    public const string SessionCompleted = "checkout.session.completed";

    /// <summary>A delayed payment method settled.</summary>
    public const string SessionAsyncPaymentSucceeded = "checkout.session.async_payment_succeeded";

    /// <summary>A delayed payment method failed.</summary>
    public const string SessionAsyncPaymentFailed = "checkout.session.async_payment_failed";

    /// <summary>A Checkout Session lapsed unpaid.</summary>
    public const string SessionExpired = "checkout.session.expired";

    /// <summary>A charge was refunded, fully or in part.</summary>
    public const string ChargeRefunded = "charge.refunded";
}
