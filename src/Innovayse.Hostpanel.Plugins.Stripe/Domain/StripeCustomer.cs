namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>The members of a Stripe customer the plugin reads.</summary>
/// <param name="Id">The customer id (<c>cus_...</c>).</param>
/// <param name="ClientReference">
/// The host's client reference the plugin stored in the customer's metadata; null when none.
/// </param>
/// <param name="DefaultMethodId">The customer's default payment method (<c>pm_...</c>); null when none is set.</param>
/// <param name="Created">When the customer was created, as Unix seconds; 0 when Stripe did not report it.</param>
internal sealed record StripeCustomer(string Id, string? ClientReference, string? DefaultMethodId, long Created);
