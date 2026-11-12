using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary><see cref="StripeCardDisplay"/>: only words in the table and well formed digits reach the host.</summary>
public sealed class StripeCardDisplayTests
{
    /// <summary>Each brand word Stripe sends maps to its display name.</summary>
    /// <param name="word">Stripe's brand word.</param>
    /// <param name="expected">The display name.</param>
    [Theory]
    [InlineData("visa", "Visa")]
    [InlineData("mastercard", "Mastercard")]
    [InlineData("amex", "American Express")]
    [InlineData("diners", "Diners Club")]
    [InlineData("discover", "Discover")]
    [InlineData("jcb", "JCB")]
    [InlineData("unionpay", "UnionPay")]
    [InlineData("cartes_bancaires", "Cartes Bancaires")]
    [InlineData("eftpos_au", "EFTPOS")]
    public void Brand_MapsEachWordOfTheTable(string word, string expected)
    {
        StripeCardDisplay.Brand(word).Should().Be(expected);
    }

    /// <summary>A word that is not in the table, including unknown and a differently cased one, is not shown.</summary>
    /// <param name="word">A word that has no display name.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("unknown")]
    [InlineData("Visa")]
    [InlineData("<script>")]
    public void Brand_ShowsNothingForAWordOutsideTheTable(string? word)
    {
        StripeCardDisplay.Brand(word).Should().BeNull();
    }

    /// <summary>The last four digits are kept only as exactly four digits.</summary>
    [Fact]
    public void Last4_KeepsExactlyFourDigits()
    {
        StripeCardDisplay.Last4("4242").Should().Be("4242");
        StripeCardDisplay.Last4("424").Should().BeNull();
        StripeCardDisplay.Last4("42424").Should().BeNull();
        StripeCardDisplay.Last4("42a2").Should().BeNull();
        StripeCardDisplay.Last4(null).Should().BeNull();
    }

    /// <summary>An expiry is plausible only with a month from 1 to 12 and a year from 2000 to 2200.</summary>
    /// <param name="month">The month.</param>
    /// <param name="year">The year.</param>
    /// <param name="expected">Whether it can be an expiry.</param>
    [Theory]
    [InlineData(1, 2030, true)]
    [InlineData(12, 2200, true)]
    [InlineData(0, 2030, false)]
    [InlineData(13, 2030, false)]
    [InlineData(6, 1999, false)]
    [InlineData(6, 2201, false)]
    public void IsExpiry_ChecksTheRanges(int month, int year, bool expected)
    {
        StripeCardDisplay.IsExpiry(month, year).Should().Be(expected);
    }
}
