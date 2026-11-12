using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary>
/// <see cref="StripeReceivedMoney"/>: money is reported as taken only with a currency the plugin offers and a positive
/// amount in the host's minor units.
/// </summary>
public sealed class StripeReceivedMoneyTests
{
    /// <summary>A stated amount and currency are read in the host's units and numeric code.</summary>
    [Fact]
    public void TryRead_AUsableAmountAndCurrency_IsReadInTheHostsUnits()
    {
        var read = StripeReceivedMoney.TryRead("usd", 1001, out var money, out var rejection);

        read.Should().BeTrue();
        money.Should().Be(new StripeReceivedMoney(1001, "840"));
        rejection.Should().BeNull();
    }

    /// <summary>A currency Stripe prices in hundredths is converted to the host's minor units.</summary>
    [Fact]
    public void TryRead_ACurrencyWithAnOddUnit_IsConverted()
    {
        StripeReceivedMoney.TryRead("isk", 50000, out var money, out _).Should().BeTrue();

        money.Should().Be(new StripeReceivedMoney(500, "352"));
    }

    /// <summary>A missing or unknown currency is refused with its reason.</summary>
    /// <param name="currency">The currency, or null.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("xxx")]
    public void TryRead_AMissingOrUnknownCurrency_IsRefused(string? currency)
    {
        StripeReceivedMoney.TryRead(currency, 1001, out var money, out var rejection).Should().BeFalse();

        money.Should().BeNull();
        rejection.Should().Contain("currency");
    }

    /// <summary>
    /// A missing amount, one that is not above zero and one that cannot be a whole minor unit are refused.
    /// </summary>
    /// <param name="currency">The currency.</param>
    /// <param name="amount">The amount in Stripe's units, or null.</param>
    [Theory]
    [InlineData("usd", null)]
    [InlineData("usd", 0L)]
    [InlineData("usd", -5L)]
    [InlineData("isk", 150050L)]
    public void TryRead_AMissingOrUnusableAmount_IsRefused(string currency, long? amount)
    {
        StripeReceivedMoney.TryRead(currency, amount, out var money, out var rejection).Should().BeFalse();

        money.Should().BeNull();
        rejection.Should().Contain("amount");
    }
}
