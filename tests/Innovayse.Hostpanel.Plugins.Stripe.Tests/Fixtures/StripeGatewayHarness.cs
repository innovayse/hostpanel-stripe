using Innovayse.Hostpanel.Plugins.Stripe.Application;
using Microsoft.Extensions.Configuration;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>A gateway wired to an in-process stand-in for the Stripe API and a logger that records every message.</summary>
public sealed class StripeGatewayHarness
{
    /// <summary>A secret key distinctive enough to find in a log if it ever leaks.</summary>
    public const string SecretKey = "sk_test_UNIQUE_MARKER_123";

    /// <summary>A webhook signing secret distinctive enough to find in a log if it ever leaks.</summary>
    public const string WebhookSecret = "whsec_test_UNIQUE_MARKER_456";

    /// <summary>A Checkout Session body, open and unpaid.</summary>
    public const string OpenSession =
        """{"id":"cs_test_1","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/cs_test_1","status":"open","payment_status":"unpaid","payment_intent":null,"amount_total":1001,"currency":"usd"}""";

    /// <summary>A Checkout Session body, finished and paid.</summary>
    public const string PaidSession =
        """{"id":"cs_test_1","object":"checkout.session","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":1001,"currency":"usd"}""";

    /// <summary>A Checkout Session body, lapsed unpaid.</summary>
    public const string ExpiredSession =
        """{"id":"cs_test_1","object":"checkout.session","status":"expired","payment_status":"unpaid","payment_intent":null,"amount_total":1001,"currency":"usd"}""";

    /// <summary>Gets the stand-in for the Stripe API.</summary>
    public StubStripeHandler Stripe { get; } = new();

    /// <summary>Gets the logger every gateway built by this harness writes to.</summary>
    public CapturingLogger Log { get; } = new();

    /// <summary>Builds a gateway wired to the stand-in API.</summary>
    /// <param name="overrides">Settings that replace or add to the defaults; a null value removes the setting.</param>
    /// <param name="clock">The clock the webhook signature timestamp is checked against; the system clock when null.</param>
    /// <returns>The gateway under test.</returns>
    public StripePaymentGateway Create(Dictionary<string, string?>? overrides = null, TimeProvider? clock = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["integration:stripe:secret_key"] = SecretKey,
            ["integration:stripe:webhook_secret"] = WebhookSecret,
            ["integration:stripe:currency"] = "USD",
        };
        foreach (var (key, value) in overrides ?? [])
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new StripePaymentGateway(configuration, new TypedLogger(Log), new HttpClient(Stripe), clock);
    }
}
