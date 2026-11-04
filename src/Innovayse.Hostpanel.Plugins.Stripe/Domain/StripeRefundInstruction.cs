namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>What the plugin asks Stripe for when it refunds a paid Checkout Session.</summary>
/// <param name="PaymentIntentId">The payment intent (<c>pi_...</c>) of the paid session.</param>
/// <param name="Amount">The amount to refund in Stripe's units for the currency the payment was charged in.</param>
/// <param name="SessionId">The Checkout Session id, kept in the refund's metadata so the refund can be traced back.</param>
/// <param name="IdempotencyKey">
/// The <c>Idempotency-Key</c> sent with the call, derived from the host's refund id, so a retried refund answers the
/// first refund instead of refunding twice; null sends none (the old contract, which has no refund id).
/// </param>
internal sealed record StripeRefundInstruction(string PaymentIntentId, long Amount, string SessionId, string? IdempotencyKey = null);
