using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>The return step: when the payer comes back the session is read afresh, so the payment settles on return.</summary>
public sealed class StripePaymentReturnTests
{
    /// <summary>The harness that wires a gateway to the stand-in Stripe API.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>Returns the gateway as the return step the host calls.</summary>
    /// <returns>The gateway.</returns>
    private IPaymentReturnPlugin Gateway()
    {
        return _harness.Create();
    }

    /// <summary>A payer who comes back after paying settles the payment, and the answer carries the amount the host checks.</summary>
    [Fact]
    public async Task CompleteAsync_AfterThePayerPaid_SettlesThePaymentAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);

        var status = await Gateway().CompleteAsync("cs_test_1", new Dictionary<string, string>(), CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Paid);
        status.TransactionId.Should().Be("pi_1");
        status.AmountMinor.Should().Be(1001);
        status.Currency.Should().Be("840");
    }

    /// <summary>A payer who comes back without paying leaves the payment open, and an expired session is declined.</summary>
    [Fact]
    public async Task CompleteAsync_WhenThePayerDidNotPay_KeepsThePaymentOpenOrDeclinesItAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        _harness.Stripe.Enqueue(StripeGatewayHarness.ExpiredSession);

        var open = await Gateway().CompleteAsync("cs_test_1", new Dictionary<string, string>(), CancellationToken.None);
        var expired = await Gateway().CompleteAsync("cs_test_1", new Dictionary<string, string>(), CancellationToken.None);

        open.State.Should().Be(GatewayPaymentState.Pending);
        expired.State.Should().Be(GatewayPaymentState.Declined);
    }

    /// <summary>The values of the return request come from the payer's browser, so they change nothing: Stripe's own state is what counts.</summary>
    [Fact]
    public async Task CompleteAsync_IgnoresTheReturnParameters_AndSendsNoneToStripeAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        var forged = new Dictionary<string, string> { ["payment_status"] = "paid", ["session_id"] = "cs_other" };

        var status = await Gateway().CompleteAsync("cs_test_1", forged, CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Pending);
        var request = _harness.Stripe.Requests.Should().ContainSingle().Subject;
        request.Path.Should().Be("/v1/checkout/sessions/cs_test_1?expand%5B%5D=payment_intent.latest_charge.dispute");
        request.Body.Should().BeEmpty();
    }

    /// <summary>Completing twice, as a payer who returns twice does, reads twice and charges nothing.</summary>
    [Fact]
    public async Task CompleteAsync_CalledTwice_OnlyReadsAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        var gateway = Gateway();

        var first = await gateway.CompleteAsync("cs_test_1", new Dictionary<string, string>(), CancellationToken.None);
        var second = await gateway.CompleteAsync("cs_test_1", new Dictionary<string, string>(), CancellationToken.None);

        second.Should().Be(first);
        _harness.Stripe.Requests.Should().OnlyContain(request => request.Method == HttpMethod.Get);
    }
}
