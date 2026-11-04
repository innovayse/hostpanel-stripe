
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary><see cref="StripeCurrency"/>: the table that joins the host's numeric codes to Stripe's alpha codes.</summary>
public sealed class StripeCurrencyTests
{
    /// <summary>A known alpha code resolves to its numeric code in any case, with surrounding spaces ignored.</summary>
    /// <param name="alpha">The alpha code as saved.</param>
    /// <param name="expected">The ISO 4217 numeric code.</param>
    [Theory]
    [InlineData("USD", "840")]
    [InlineData("eur", "978")]
    [InlineData(" amd ", "051")]
    [InlineData("KWD", "414")]
    public void TryGetNumeric_ResolvesAKnownCode(string alpha, string expected)
    {
        StripeCurrency.TryGetNumeric(alpha, out var numeric).Should().BeTrue();
        numeric.Should().Be(expected);
    }

    /// <summary>An unknown, empty or absent code resolves to nothing.</summary>
    /// <param name="alpha">The alpha code as saved.</param>
    [Theory]
    [InlineData("XXX")]
    [InlineData("")]
    [InlineData(null)]
    public void TryGetNumeric_RefusesAnUnknownCode(string? alpha)
    {
        StripeCurrency.TryGetNumeric(alpha, out var numeric).Should().BeFalse();
        numeric.Should().BeEmpty();
    }

    /// <summary>The reverse lookup finds the alpha code, and nothing for a numeric code the table lacks.</summary>
    [Fact]
    public void FindAlpha_ReadsTheNumericCodeBack()
    {
        StripeCurrency.FindAlpha("840").Should().Be("USD");
        StripeCurrency.FindAlpha("999").Should().BeNull();
    }

    /// <summary>No two currencies share a numeric code, so the reverse lookup is unambiguous.</summary>
    [Fact]
    public void AllAlpha_HasUniqueNumericCodes()
    {
        var numerics = StripeCurrency.AllAlpha
            .Select(alpha => StripeCurrency.TryGetNumeric(alpha, out var numeric) ? numeric : string.Empty)
            .ToList();

        numerics.Should().OnlyHaveUniqueItems().And.NotContain(string.Empty);
        numerics.Should().OnlyContain(code => code.Length == 3);
    }
}
