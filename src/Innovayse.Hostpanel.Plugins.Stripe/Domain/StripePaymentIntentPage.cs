namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>One page of a customer's PaymentIntents, from a list (newest first) or from a search.</summary>
/// <param name="Items">The intents of the page.</param>
/// <param name="HasMore">Whether Stripe holds more intents than this page returned.</param>
internal sealed record StripePaymentIntentPage(IReadOnlyList<StripePaymentIntent> Items, bool HasMore);
