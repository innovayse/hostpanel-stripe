using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>What the plugin asks Stripe for when it opens a page on which a payer saves a payment method.</summary>
/// <param name="CustomerId">The customer the method is saved for.</param>
/// <param name="ReturnUrl">The absolute https address Stripe sends the payer back to, on success and on cancel.</param>
/// <param name="MethodTypes">The types the page offers; never empty.</param>
/// <param name="Currency">
/// The upper-case alpha code of the currency, which Stripe needs on a setup page that offers a bank debit; null when
/// only a card is offered.
/// </param>
internal sealed record StripeSetupInstruction(
    string CustomerId,
    string ReturnUrl,
    IReadOnlyList<StripePaymentMethodType> MethodTypes,
    string? Currency);
