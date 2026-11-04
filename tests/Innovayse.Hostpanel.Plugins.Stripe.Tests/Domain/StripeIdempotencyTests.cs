using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary><see cref="StripeIdempotency"/>: a retry repeats the key, a changed request does not.</summary>
public sealed class StripeIdempotencyTests
{
    /// <summary>The return address used by every case.</summary>
    private const string ReturnUrl = "https://portal.example.com/payment/result?invoice=7";

    /// <summary>The same order, amount, currency and address give the same key.</summary>
    [Fact]
    public void CheckoutKey_IsStableForTheSameRequest()
    {
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl)
            .Should().Be(StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl));
    }

    /// <summary>A changed amount, currency or return address gives another key, so Stripe never replays a stale session.</summary>
    [Fact]
    public void CheckoutKey_ChangesWhenAnythingSentChanges()
    {
        var baseline = StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl);

        StripeIdempotency.CheckoutKey("INV7", 1002, "USD", ReturnUrl).Should().NotBe(baseline);
        StripeIdempotency.CheckoutKey("INV7", 1001, "EUR", ReturnUrl).Should().NotBe(baseline);
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl + "&x=1").Should().NotBe(baseline);
    }

    /// <summary>The key starts with the order number and stays inside Stripe's 255 character limit for the longest order number.</summary>
    [Fact]
    public void CheckoutKey_FitsStripesLimitForTheLongestOrderNumber()
    {
        var key = StripeIdempotency.CheckoutKey(new string('A', 200), 1001, "USD", ReturnUrl);

        key.Should().StartWith("checkout-AAAA");
        key.Length.Should().BeLessThanOrEqualTo(255);
    }

    /// <summary>A refund key is derived from the host's refund id alone, so a retry repeats it and another refund differs.</summary>
    [Fact]
    public void RefundKey_IsStablePerRefundIdAndDiffersBetweenRefunds()
    {
        StripeIdempotency.RefundKey("abc123").Should().Be("refund-abc123").And.Be(StripeIdempotency.RefundKey("abc123"));
        StripeIdempotency.RefundKey("abc124").Should().NotBe(StripeIdempotency.RefundKey("abc123"));
    }

    /// <summary>A refund key for the longest id the host issues stays inside Stripe's 255 character limit.</summary>
    [Fact]
    public void RefundKey_FitsStripesLimitForTheLongestRefundId()
    {
        StripeIdempotency.RefundKey(new string('r', 64)).Length.Should().BeLessThanOrEqualTo(255);
    }

    /// <summary>A key built from nothing would protect nothing, so a blank refund id is refused.</summary>
    /// <param name="refundId">A refund id that is null, empty or white space.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void RefundKey_RefusesABlankRefundId(string? refundId)
    {
        var act = () => StripeIdempotency.RefundKey(refundId!);

        act.Should().Throw<ArgumentException>();
    }
}
