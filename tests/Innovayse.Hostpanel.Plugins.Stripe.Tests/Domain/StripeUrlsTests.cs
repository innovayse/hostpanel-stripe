using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary><see cref="StripeUrls"/>: an address is passed on only when it is an absolute https address.</summary>
public sealed class StripeUrlsTests
{
    /// <summary>An absolute https address is accepted.</summary>
    [Fact]
    public void IsHttps_AcceptsAnAbsoluteHttpsAddress()
    {
        StripeUrls.IsHttps("https://hooks.stripe.com/redirect/authenticate/src_1?client_secret=x").Should().BeTrue();
    }

    /// <summary>
    /// An address in clear, a relative one, another scheme, a blank one and an over long one are refused.
    /// </summary>
    /// <param name="value">An address that must be refused.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://hooks.stripe.com/x")]
    [InlineData("/relative/path")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/x")]
    public void IsHttps_RefusesAnythingElse(string? value)
    {
        StripeUrls.IsHttps(value).Should().BeFalse();
    }

    /// <summary>An address of more than 2048 characters is refused.</summary>
    [Fact]
    public void IsHttps_RefusesAnAddressThatIsTooLong()
    {
        StripeUrls.IsHttps("https://example.com/" + new string('a', 2048)).Should().BeFalse();
    }
}
