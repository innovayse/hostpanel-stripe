namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>What the plugin asks Stripe for when it charges a saved card without the payer present.</summary>
/// <param name="CustomerId">The customer the card belongs to.</param>
/// <param name="MethodId">The saved card to charge.</param>
/// <param name="Amount">The amount in Stripe's units for <paramref name="Currency"/>.</param>
/// <param name="Currency">The currency as an upper-case alpha code.</param>
/// <param name="InvoiceReference">
/// The host's invoice reference, cut to the length Stripe accepts; shown in the description and kept in metadata.
/// </param>
/// <param name="ChargeKey">
/// The host's idempotency key; kept in the intent's metadata so the charge can be found again.
/// </param>
/// <param name="IdempotencyKey">
/// The <c>Idempotency-Key</c> sent with the call, derived from <paramref name="ChargeKey"/>.
/// </param>
internal sealed record StripeIntentInstruction(
    string CustomerId,
    string MethodId,
    long Amount,
    string Currency,
    string InvoiceReference,
    string ChargeKey,
    string IdempotencyKey);
