namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Configuration;

/// <summary>
/// Setting keys of the plugin, matching the <c>key</c> values declared in <c>plugin.json</c> (which stays
/// literal: it is data the host reads, not compiled C#). The first two are the keys the host stored under the
/// built-in provider, so an existing installation keeps its credentials.
/// </summary>
internal static class StripeConfigKeys
{
    /// <summary>Key for the secret API key (<c>sk_</c> or a restricted <c>rk_</c> key).</summary>
    public const string SecretKey = "secret_key";

    /// <summary>Key for the publishable API key (<c>pk_</c>), the one a browser may see.</summary>
    public const string PublishableKey = "publishable_key";

    /// <summary>Key for the webhook signing secret (<c>whsec_</c>).</summary>
    public const string WebhookSecret = "webhook_secret";

    /// <summary>Key for the ISO 4217 alpha code of the currency the plugin charges in.</summary>
    public const string Currency = "currency";
}
