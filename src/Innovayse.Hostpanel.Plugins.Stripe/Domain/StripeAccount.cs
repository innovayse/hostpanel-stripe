namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>The members of the Stripe account behind a secret key that the connection check reads.</summary>
/// <param name="Id">The account id (<c>acct_...</c>).</param>
/// <param name="ChargesEnabled">Whether the account may take payments right now.</param>
internal sealed record StripeAccount(string Id, bool ChargesEnabled);
