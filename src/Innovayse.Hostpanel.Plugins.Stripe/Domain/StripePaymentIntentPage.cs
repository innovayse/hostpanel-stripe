namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>One page of a customer's PaymentIntents, newest first.</summary>
/// <param name="Items">The intents of the page.</param>
/// <param name="HasMore">Whether Stripe holds older intents beyond this page.</param>
internal sealed record StripePaymentIntentPage(IReadOnlyList<StripePaymentIntent> Items, bool HasMore);
