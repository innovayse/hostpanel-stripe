using System.Net;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Lifecycle;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>The admin's Test connection: the account behind the key is read and the answer is a fixed sentence.</summary>
public sealed class StripeConnectionCheckTests
{
    /// <summary>An account that takes payments.</summary>
    private const string ActiveAccount = """{"id":"acct_1","object":"account","charges_enabled":true}""";

    /// <summary>An account that cannot take payments yet.</summary>
    private const string RestrictedAccount = """{"id":"acct_1","object":"account","charges_enabled":false}""";

    /// <summary>The harness that wires a gateway to the stand-in Stripe API.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>Runs the check on a gateway with the given settings.</summary>
    /// <param name="settings">The settings that replace the defaults of the harness.</param>
    /// <returns>The report.</returns>
    private async Task<PluginStatusReport> CheckAsync(Dictionary<string, string?>? settings = null)
    {
        return await ((IPluginStatus)_harness.Create(settings)).GetStatusAsync(CancellationToken.None);
    }

    /// <summary>An account that takes payments, with a webhook secret saved, is healthy; the call reads the account with the saved key.</summary>
    [Fact]
    public async Task GetStatusAsync_ForAnActiveAccount_IsHealthyAsync()
    {
        _harness.Stripe.Enqueue(ActiveAccount);

        var report = await CheckAsync();

        report.Health.Should().Be(PluginHealth.Healthy);
        var request = _harness.Stripe.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Get);
        request.Path.Should().Be("/v1/account");
        request.Authorization.Should().Be("Bearer " + StripeGatewayHarness.SecretKey);
    }

    /// <summary>Without a webhook secret the plugin works but cannot verify events, which is worth a warning.</summary>
    [Fact]
    public async Task GetStatusAsync_WithoutAWebhookSecret_IsDegradedAsync()
    {
        _harness.Stripe.Enqueue(ActiveAccount);

        var report = await CheckAsync(new() { ["integration:stripe:webhook_secret"] = null });

        report.Health.Should().Be(PluginHealth.Degraded);
        report.Detail.Should().Contain("webhook_secret");
    }

    /// <summary>An account that cannot take payments is degraded.</summary>
    [Fact]
    public async Task GetStatusAsync_ForAnAccountThatCannotTakePayments_IsDegradedAsync()
    {
        _harness.Stripe.Enqueue(RestrictedAccount);

        var report = await CheckAsync();

        report.Health.Should().Be(PluginHealth.Degraded);
    }

    /// <summary>A key Stripe does not accept makes the plugin unavailable, and the report never repeats Stripe's text or the key.</summary>
    [Fact]
    public async Task GetStatusAsync_ForARefusedKey_IsUnavailableWithoutLeakingAnythingAsync()
    {
        _harness.Stripe.Enqueue(HttpStatusCode.Unauthorized, """{"error":{"type":"invalid_request_error","message":"Invalid API Key provided: sk_test_UNIQUE_MARKER_123"}}""");

        var report = await CheckAsync();

        report.Health.Should().Be(PluginHealth.Unavailable);
        report.Detail.Should().NotContain(StripeGatewayHarness.SecretKey).And.NotContain("Invalid API Key");
        _harness.Log.Messages.Should().OnlyContain(message => !message.Contains(StripeGatewayHarness.SecretKey));
    }

    /// <summary>A restricted key without the permission to read the account is accepted, so the plugin is degraded and not unavailable.</summary>
    [Fact]
    public async Task GetStatusAsync_ForAKeyThatMayNotReadTheAccount_IsDegradedAsync()
    {
        _harness.Stripe.Enqueue(HttpStatusCode.Forbidden, """{"error":{"type":"invalid_request_error"}}""");

        var report = await CheckAsync();

        report.Health.Should().Be(PluginHealth.Degraded);
    }

    /// <summary>A failure to reach Stripe makes the plugin unavailable.</summary>
    [Fact]
    public async Task GetStatusAsync_WhenStripeCannotBeReached_IsUnavailableAsync()
    {
        _harness.Stripe.EnqueueFailure(new HttpRequestException("connection refused"));

        var report = await CheckAsync();

        report.Health.Should().Be(PluginHealth.Unavailable);
    }

    /// <summary>A missing key, or a publishable key, is reported without any call to Stripe.</summary>
    /// <param name="key">The saved key.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("pk_test_publishable")]
    public async Task GetStatusAsync_ForAMissingOrWrongKindOfKey_IsUnavailableWithoutACallAsync(string? key)
    {
        var report = await CheckAsync(new() { ["integration:stripe:secret_key"] = key });

        report.Health.Should().Be(PluginHealth.Unavailable);
        report.Detail.Should().NotContain("pk_test");
        _harness.Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>An answer that is not an account is reported as unavailable instead of raising.</summary>
    [Fact]
    public async Task GetStatusAsync_ForAnAnswerThatIsNotAnAccount_IsUnavailableAsync()
    {
        _harness.Stripe.Enqueue("""{"object":"account"}""");

        var report = await CheckAsync();

        report.Health.Should().Be(PluginHealth.Unavailable);
    }
}
