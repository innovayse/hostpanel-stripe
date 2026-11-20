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
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, "cus_Test1")
            .Should().Be(StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, "cus_Test1"));
    }

    /// <summary>
    /// A changed amount, currency, return address or customer gives another key, so Stripe never replays a stale
    /// session.
    /// </summary>
    [Fact]
    public void CheckoutKey_ChangesWhenAnythingSentChanges()
    {
        var baseline = StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, "cus_Test1");

        StripeIdempotency.CheckoutKey("INV7", 1002, "USD", ReturnUrl, "cus_Test1").Should().NotBe(baseline);
        StripeIdempotency.CheckoutKey("INV7", 1001, "EUR", ReturnUrl, "cus_Test1").Should().NotBe(baseline);
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl + "&x=1", "cus_Test1").Should().NotBe(baseline);
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, "cus_Test2").Should().NotBe(baseline);
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, null).Should().NotBe(baseline);
    }

    /// <summary>The key starts with the order number and stays inside Stripe's 255 character limit for the longest order number.</summary>
    [Fact]
    public void CheckoutKey_FitsStripesLimitForTheLongestOrderNumber()
    {
        var key = StripeIdempotency.CheckoutKey(new string('A', 200), 1001, "USD", ReturnUrl, "cus_Test1");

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

    /// <summary>A customer key repeats for the same reference and contact details and changes with either.</summary>
    [Fact]
    public void CustomerKey_RepeatsForTheSameRequestAndChangesWithTheContactDetails()
    {
        var baseline = StripeIdempotency.CustomerKey("client-7", "a@example.com", "Ann");

        StripeIdempotency.CustomerKey("client-7", "a@example.com", "Ann").Should().Be(baseline);
        StripeIdempotency.CustomerKey("client-7", "b@example.com", "Ann").Should().NotBe(baseline);
        StripeIdempotency.CustomerKey("client-7", "a@example.com", null).Should().NotBe(baseline);
        StripeIdempotency.CustomerKey("client-8", "a@example.com", "Ann").Should().NotBe(baseline);
        baseline.Should().StartWith("customer-client-7-");
    }

    /// <summary>A customer key for the longest reference stays inside Stripe's 255 character limit.</summary>
    [Fact]
    public void CustomerKey_FitsStripesLimitForTheLongestReference()
    {
        StripeIdempotency.CustomerKey(new string('c', 128), null, null).Length.Should().BeLessThanOrEqualTo(255);
    }

    /// <summary>
    /// The charge key and the authentication key come from the host's key and differ from each other.
    /// </summary>
    [Fact]
    public void StoredChargeKey_AndAuthenticationKey_AreDerivedFromTheHostKeyAndDiffer()
    {
        StripeIdempotency.StoredChargeKey("attempt-1").Should().Be("storedcharge-attempt-1");
        StripeIdempotency.AuthenticationKey("attempt-1").Should().Be("authenticate-attempt-1");
        StripeIdempotency.StoredChargeKey("attempt-1").Should().NotBe(StripeIdempotency.StoredChargeKey("attempt-2"));
        StripeIdempotency.StoredChargeKey(new string('k', 64)).Length.Should().BeLessThanOrEqualTo(255);
    }

    /// <summary>A stored charge key built from nothing would protect nothing, so a blank host key is refused.</summary>
    /// <param name="hostKey">A host key that is null, empty or white space.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void StoredChargeKey_AndAuthenticationKey_RefuseABlankHostKey(string? hostKey)
    {
        var charge = () => StripeIdempotency.StoredChargeKey(hostKey!);
        var authenticate = () => StripeIdempotency.AuthenticationKey(hostKey!);

        charge.Should().Throw<ArgumentException>();
        authenticate.Should().Throw<ArgumentException>();
    }

    /// <summary>The extra value is part of the key: a changed one is a new key, and none is the same as an empty one.</summary>
    [Fact]
    public void CheckoutKey_ChangesWithTheExtraValue()
    {
        var plain = StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, null);

        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, null, "payer@example.com").Should().NotBe(plain);
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, null, "a@example.com")
            .Should().NotBe(StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, null, "b@example.com"));
        StripeIdempotency.CheckoutKey("INV7", 1001, "USD", ReturnUrl, null, string.Empty).Should().Be(plain);
    }
}
