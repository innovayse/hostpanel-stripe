namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Configuration;

/// <summary>
/// Setting keys of the plugin, matching the <c>key</c> values declared in <c>plugin.json</c> (which stays
/// literal: it is data the host reads, not compiled C#). The secret key and the webhook secret are the keys the
/// host stored under the built-in provider, so an existing installation keeps its credentials.
/// </summary>
internal static class StripeConfigKeys
{
    /// <summary>Key for the secret API key (<c>sk_</c> or a restricted <c>rk_</c> key).</summary>
    public const string SecretKey = "secret_key";

    /// <summary>Key for the webhook signing secret (<c>whsec_</c>).</summary>
    public const string WebhookSecret = "webhook_secret";

    /// <summary>Key for the ISO 4217 alpha code of the currency the plugin charges in.</summary>
    public const string Currency = "currency";

    /// <summary>Key for the switch that turns on Stripe Tax and the Stripe invoice of a Checkout payment.</summary>
    public const string AutomaticTax = "automatic_tax";

    /// <summary>Key for how hard a card payment asks the payer to authenticate.</summary>
    public const string ThreeDSecure = "three_d_secure";

    /// <summary>Key for the text added to the statement descriptor of a card payment.</summary>
    public const string StatementDescriptorSuffix = "statement_descriptor_suffix";

    /// <summary>Key for the payment method types Checkout offers.</summary>
    public const string PaymentMethodTypes = "payment_method_types";

    /// <summary>Key for the switch that charges each invoice in its own currency instead of one currency per instance.</summary>
    public const string MultiCurrency = "multi_currency";
}
