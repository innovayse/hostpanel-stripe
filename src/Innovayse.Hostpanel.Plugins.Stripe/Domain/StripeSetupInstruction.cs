namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>What the plugin asks Stripe for when it opens a page on which a payer saves a card.</summary>
/// <param name="CustomerId">The customer the card is saved for.</param>
/// <param name="ReturnUrl">The absolute https address Stripe sends the payer back to, on success and on cancel.</param>
internal sealed record StripeSetupInstruction(string CustomerId, string ReturnUrl);
