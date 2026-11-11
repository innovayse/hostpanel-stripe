
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary>
/// <see cref="StripeAmount"/>: the one conversion between ISO 4217 minor units and the integers Stripe takes and
/// reports, including the currencies where Stripe departs from ISO.
/// </summary>
public sealed class StripeAmountTests
{
    /// <summary>Currencies Stripe treats like ISO 4217 are sent as the plain minor unit.</summary>
    /// <param name="amountMinor">The amount in ISO minor units.</param>
    /// <param name="currency">The ISO 4217 alpha code.</param>
    /// <param name="expected">The integer Stripe expects.</param>
    [Theory]
    [InlineData(1001, "USD", 1001)]
    [InlineData(1000, "usd", 1000)]
    [InlineData(1501, "JPY", 1501)]
    [InlineData(2500, "KRW", 2500)]
    public void ToStripe_SendsTheIsoMinorUnitForOrdinaryCurrencies(long amountMinor, string currency, long expected)
    {
        StripeAmount.ToStripe(amountMinor, currency).Should().Be(expected);
    }

    /// <summary>ISK and UGX have no ISO minor unit but Stripe prices them in hundredths, so the whole amount is sent times 100.</summary>
    /// <param name="amountMinor">The amount in ISO minor units.</param>
    /// <param name="currency">The ISO 4217 alpha code.</param>
    /// <param name="expected">The integer Stripe expects.</param>
    [Theory]
    [InlineData(1500, "ISK", 150000)]
    [InlineData(1500, "isk", 150000)]
    [InlineData(2000, "UGX", 200000)]
    public void ToStripe_SendsIskAndUgxTimesOneHundred(long amountMinor, string currency, long expected)
    {
        StripeAmount.ToStripe(amountMinor, currency).Should().Be(expected);
    }

    /// <summary>A three-decimal currency amount that already ends in 0 is sent unchanged.</summary>
    /// <param name="amountMinor">The amount in ISO minor units (thousandths).</param>
    /// <param name="currency">The ISO 4217 alpha code.</param>
    [Theory]
    [InlineData(1230, "KWD")]
    [InlineData(1010, "BHD")]
    [InlineData(12350, "JOD")]
    [InlineData(10, "OMR")]
    [InlineData(5000, "TND")]
    public void ToStripe_SendsAThreeDecimalAmountThatEndsInZeroUnchanged(long amountMinor, string currency)
    {
        StripeAmount.ToStripe(amountMinor, currency).Should().Be(amountMinor);
    }

    /// <summary>A three-decimal currency amount that does not end in 0 is refused, never rounded to a different charge.</summary>
    /// <param name="amountMinor">The amount in ISO minor units (thousandths).</param>
    /// <param name="currency">The ISO 4217 alpha code.</param>
    [Theory]
    [InlineData(1234, "KWD")]
    [InlineData(1235, "KWD")]
    [InlineData(1005, "BHD")]
    [InlineData(4, "OMR")]
    public void ToStripe_RefusesAThreeDecimalAmountItCannotWriteExactly(long amountMinor, string currency)
    {
        var act = () => StripeAmount.ToStripe(amountMinor, currency);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>An amount whose Stripe form does not fit in a long is refused instead of wrapping around.</summary>
    [Fact]
    public void ToStripe_RefusesAnAmountThatOverflows()
    {
        var act = () => StripeAmount.ToStripe(long.MaxValue / 10, "ISK");

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>An amount Stripe reports is converted to the ISO minor units the host compares against an invoice.</summary>
    /// <param name="stripeAmount">The integer Stripe reported.</param>
    /// <param name="currency">The ISO 4217 alpha code.</param>
    /// <param name="expected">The amount in ISO 4217 minor units.</param>
    [Theory]
    [InlineData(1001, "usd", 1001)]
    [InlineData(1501, "jpy", 1501)]
    [InlineData(150000, "isk", 1500)]
    [InlineData(200000, "ugx", 2000)]
    [InlineData(1230, "kwd", 1230)]
    public void ToMinorUnits_ReadsStripeUnitsBackToIsoMinorUnits(long stripeAmount, string currency, long expected)
    {
        StripeAmount.ToMinorUnits(stripeAmount, currency).Should().Be(expected);
    }

    /// <summary>An amount of ISK or UGX that is not a whole multiple of 100 is unknown, never rounded.</summary>
    /// <param name="stripeAmount">The amount in Stripe's units.</param>
    /// <param name="currency">The currency.</param>
    [Theory]
    [InlineData(150050, "isk")]
    [InlineData(1, "ugx")]
    [InlineData(-150050, "ISK")]
    public void ToMinorUnits_ReturnsNullForARemainderOnAHundredthsCurrency(long stripeAmount, string currency)
    {
        StripeAmount.ToMinorUnits(stripeAmount, currency).Should().BeNull();
    }
}
