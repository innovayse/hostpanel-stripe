using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>
/// The refund the host calls with a stable refund id: that id travels to Stripe as the <c>Idempotency-Key</c>, so a
/// retry of one refund cannot refund twice, while another refund of the same payment is not blocked by it.
/// </summary>
public sealed class StripeRefundIdempotencyTests
{
    /// <summary>The refund id the host stored before the first call.</summary>
    private const string RefundId = "9f2c1a7e5b3d4c0f8a6e";

    /// <summary>The gateway, its Stripe stand-in and its log.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>The refund id becomes the idempotency key of the refund request, called the way the host calls it.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_SendsTheRefundIdAsTheIdempotencyKeyAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_1","object":"refund"}""");
        IPaymentPlugin plugin = _harness.Create();

        var reference = await plugin.RefundAsync(new RefundInstruction("cs_test_1", 500, RefundId, AlreadyRefundedMinor: 0), CancellationToken.None);

        reference.Should().Be("re_1");
        var refund = _harness.Stripe.Requests[1];
        refund.Path.Should().Be("/v1/refunds");
        refund.IdempotencyKey.Should().Be("refund-" + RefundId);
        refund.Body.Should().Contain("payment_intent=pi_1").And.Contain("amount=500");
    }

    /// <summary>A retry of the same refund repeats the key, so Stripe answers the first refund and the caller gets the same reference.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_RepeatsTheKeyAndTheReferenceOnARetryAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_1"}""");
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_1"}""");
        var gateway = _harness.Create();
        var instruction = new RefundInstruction("cs_test_1", 500, RefundId, AlreadyRefundedMinor: 0);

        var first = await gateway.RefundAsync(instruction, CancellationToken.None);
        var retry = await gateway.RefundAsync(instruction, CancellationToken.None);

        retry.Should().Be(first);
        var keys = _harness.Stripe.Requests.Where(request => request.Path == "/v1/refunds").Select(request => request.IdempotencyKey);
        keys.Should().Equal("refund-" + RefundId, "refund-" + RefundId);
    }

    /// <summary>Two partial refunds of the same amount have different ids, so their keys differ and neither is taken for a repeat of the other.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_GivesAnotherRefundAnotherKeyAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_1"}""");
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_2"}""");
        var gateway = _harness.Create();

        await gateway.RefundAsync(new RefundInstruction("cs_test_1", 500, "a", AlreadyRefundedMinor: 0), CancellationToken.None);
        await gateway.RefundAsync(new RefundInstruction("cs_test_1", 500, "b", AlreadyRefundedMinor: 0), CancellationToken.None);

        var keys = _harness.Stripe.Requests.Where(request => request.Path == "/v1/refunds").Select(request => request.IdempotencyKey);
        keys.Should().Equal("refund-a", "refund-b");
    }

    /// <summary>The overload without a refund id sends no key, because two partial refunds of one amount are both legitimate there.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_WithoutARefundIdSendsNoKeyAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_1"}""");

        await _harness.Create().RefundAsync("cs_test_1", 500, CancellationToken.None);

        _harness.Stripe.Requests[1].IdempotencyKey.Should().BeNull();
    }

    /// <summary>An instruction with a blank refund id is refused before any request is made, since a key built from nothing would protect nothing.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_RefusesABlankRefundIdAsync()
    {
        var act = () => _harness.Create().RefundAsync(new RefundInstruction("cs_test_1", 500, " ", AlreadyRefundedMinor: 0), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _harness.Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A refund of nothing is refused on this overload too, before any request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_RefusesANonPositiveAmountAsync()
    {
        var act = () => _harness.Create().RefundAsync(new RefundInstruction("cs_test_1", 0, RefundId, AlreadyRefundedMinor: 0), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _harness.Stripe.Requests.Should().BeEmpty();
    }
}
