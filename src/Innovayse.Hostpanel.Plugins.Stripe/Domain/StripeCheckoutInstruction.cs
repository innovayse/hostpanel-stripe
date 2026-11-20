namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>What the plugin asks Stripe for when it opens a Checkout Session, already in Stripe's units and limits.</summary>
/// <param name="OrderNumber">The merchant order number, cut to the length Stripe accepts; sent as the client reference and as metadata.</param>
/// <param name="ProductName">The line item name, cut to the length Stripe accepts.</param>
/// <param name="ReturnUrl">The absolute address Stripe sends the payer back to, on success and on cancel.</param>
/// <param name="Currency">The currency as an upper-case alpha code.</param>
/// <param name="Amount">The amount in Stripe's units for <paramref name="Currency"/>.</param>
/// <param name="Locale">The hosted page language, or <c>auto</c> to let Stripe detect it.</param>
/// <param name="CustomerId">
/// The Stripe customer the card is saved on for later off session charges, or null for a plain one-off payment.
/// </param>
/// <param name="PayerEmail">
/// The payer's e-mail address: it prefills the Checkout page when there is no customer and is where Stripe sends the
/// receipt; null when the host sent none.
/// </param>
/// <param name="Options">The administrator's choices for every session.</param>
/// <param name="IdempotencyKey">Makes a retried call open no second session.</param>
internal sealed record StripeCheckoutInstruction(
    string OrderNumber,
    string ProductName,
    string ReturnUrl,
    string Currency,
    long Amount,
    string Locale,
    string? CustomerId,
    string? PayerEmail,
    StripeCheckoutOptions Options,
    string IdempotencyKey);
