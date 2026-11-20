using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Infrastructure;

/// <summary>The check the gateway uses to keep one transport while the saved secret key does not change.</summary>
public sealed class StripeTransportReuseTests
{
    /// <summary>A transport is reused for the key it was built with and for no other.</summary>
    [Fact]
    public void UsesKey_IsTrueOnlyForTheKeyTheTransportWasBuiltWith()
    {
        var transport = new StripeTransport(new HttpClient(new StubStripeHandler()), "sk_test_first", TimeProvider.System);

        transport.UsesKey("sk_test_first").Should().BeTrue();
        transport.UsesKey("sk_test_second").Should().BeFalse();
        transport.UsesKey("SK_TEST_FIRST").Should().BeFalse();
    }

    /// <summary>Two calls through one gateway reuse the transport and both carry the saved key.</summary>
    [Fact]
    public async Task TwoCallsThroughOneGateway_BothCarryTheSavedKeyAsync()
    {
        var harness = new StripeGatewayHarness();
        harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        var gateway = harness.Create();

        await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);
        await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);

        harness.Stripe.Requests.Should().HaveCount(2)
            .And.OnlyContain(request => request.Authorization == "Bearer " + StripeGatewayHarness.SecretKey);
    }
}
