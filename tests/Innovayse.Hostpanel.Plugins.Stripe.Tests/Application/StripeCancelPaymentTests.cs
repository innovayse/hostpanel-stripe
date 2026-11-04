using System.Net;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>Cancelling an unpaid payment: an open Checkout Session is expired, and every other state is reported as a result, not an exception.</summary>
public sealed class StripeCancelPaymentTests
{
    /// <summary>The gateway, its Stripe stand-in and its log.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>The gateway is discoverable as the optional cancel capability, so the host can ask it.</summary>
    [Fact]
    public void Gateway_IsAPaymentCancelPlugin()
    {
        _harness.Create().Should().BeAssignableTo<IPaymentCancelPlugin>();
    }

    /// <summary>An open session is read and then expired; the session id is the reference.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CancelPaymentAsync_ExpiresAnOpenSessionAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        _harness.Stripe.Enqueue(StripeGatewayHarness.ExpiredSession);

        var result = await _harness.Create().CancelPaymentAsync("cs_test_1", CancellationToken.None);

        result.Should().Be(new PaymentCancelResult(PaymentCancelOutcome.Cancelled, "cs_test_1"));
        _harness.Stripe.Requests.Should().HaveCount(2);
        _harness.Stripe.Requests[0].Method.Should().Be(HttpMethod.Get);
        _harness.Stripe.Requests[1].Method.Should().Be(HttpMethod.Post);
        _harness.Stripe.Requests[1].Path.Should().Be("/v1/checkout/sessions/cs_test_1/expire");
        _harness.Stripe.Requests[1].Authorization.Should().Be("Bearer " + StripeGatewayHarness.SecretKey);
    }

    /// <summary>A repeated cancel finds the session already expired and changes nothing.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CancelPaymentAsync_ReportsAnExpiredSessionAsAlreadyCancelledAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.ExpiredSession);

        var result = await _harness.Create().CancelPaymentAsync("cs_test_1", CancellationToken.None);

        result.Outcome.Should().Be(PaymentCancelOutcome.AlreadyCancelled);
        _harness.Stripe.Requests.Should().ContainSingle().Which.Method.Should().Be(HttpMethod.Get);
    }

    /// <summary>A paid session cannot be cancelled; a refund is the way back, and no expire request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CancelPaymentAsync_ReportsAPaidSessionAsNotCancellableAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);

        var result = await _harness.Create().CancelPaymentAsync("cs_test_1", CancellationToken.None);

        result.Outcome.Should().Be(PaymentCancelOutcome.NotCancellable);
        _harness.Stripe.Requests.Should().ContainSingle();
    }

    /// <summary>A session Stripe does not know has nothing to expire: a result, not an exception.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CancelPaymentAsync_ReportsAnUnknownSessionAsNotCancellableAsync()
    {
        _harness.Stripe.Enqueue(HttpStatusCode.NotFound, """{"error":{"type":"invalid_request_error","code":"resource_missing"}}""");

        var result = await _harness.Create().CancelPaymentAsync("cs_test_1", CancellationToken.None);

        result.Should().Be(new PaymentCancelResult(PaymentCancelOutcome.NotCancellable, null));
    }

    /// <summary>The payer finishes between the read and the expire: Stripe refuses, the session is read again and reported as it now is.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CancelPaymentAsync_ReportsWhatTheSessionBecameWhenTheExpireLostARaceAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        _harness.Stripe.Enqueue(HttpStatusCode.BadRequest, """{"error":{"type":"invalid_request_error","code":"resource_invalid"}}""");
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);

        var result = await _harness.Create().CancelPaymentAsync("cs_test_1", CancellationToken.None);

        result.Outcome.Should().Be(PaymentCancelOutcome.NotCancellable);
    }

    /// <summary>When the expire fails and the session is still open the outcome is unknown, so the failure is raised.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CancelPaymentAsync_RaisesAFailureWhileTheSessionIsStillOpenAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        _harness.Stripe.Enqueue(HttpStatusCode.InternalServerError, """{"error":{"type":"api_error"}}""");
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);

        var act = () => _harness.Create().CancelPaymentAsync("cs_test_1", CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.HttpStatus.Should().Be(500);
    }

    /// <summary>A gateway order id that is not a Checkout Session id never reaches the request path.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CancelPaymentAsync_RefusesAnIdThatIsNotASessionAsync()
    {
        var act = () => _harness.Create().CancelPaymentAsync("../v1/charges", CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _harness.Stripe.Requests.Should().BeEmpty();
    }
}
