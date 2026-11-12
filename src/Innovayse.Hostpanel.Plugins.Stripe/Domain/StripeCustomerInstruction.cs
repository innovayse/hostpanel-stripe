namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// What the plugin asks Stripe for when it creates a customer, already cut to the limits Stripe accepts.
/// </summary>
/// <param name="ClientReference">
/// The host's client reference; stored in the customer's metadata so it can be found again.
/// </param>
/// <param name="Email">The client's e-mail address; null sends none.</param>
/// <param name="Name">The client's display name; null sends none.</param>
/// <param name="IdempotencyKey">
/// Makes a repeated call within a day answer the first customer instead of creating another.
/// </param>
internal sealed record StripeCustomerInstruction(
    string ClientReference, string? Email, string? Name, string IdempotencyKey);
