using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary><see cref="StripeErrorCodes"/>: a code from Stripe is kept only when it is a plain machine word.</summary>
public sealed class StripeErrorCodesTests
{
    /// <summary>Stripe's own codes pass unchanged.</summary>
    /// <param name="code">A code Stripe sends.</param>
    [Theory]
    [InlineData("card_declined")]
    [InlineData("authentication_required")]
    [InlineData("invalid_request_error")]
    [InlineData("a1")]
    public void Read_KeepsAPlainCode(string code)
    {
        StripeErrorCodes.Read(code).Should().Be(code);
    }

    /// <summary>
    /// Text that is not a plain code, such as a sentence or a code with upper case letters, is dropped.
    /// </summary>
    /// <param name="code">A value that is not a plain code.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Your card was declined.")]
    [InlineData("Card_Declined")]
    [InlineData("card-declined")]
    [InlineData("sk_test_secret key")]
    public void Read_DropsWhatIsNotAPlainCode(string? code)
    {
        StripeErrorCodes.Read(code).Should().BeNull();
    }

    /// <summary>A code of 64 characters is kept and one of 65 is dropped.</summary>
    [Fact]
    public void Read_IsBoundedInLength()
    {
        StripeErrorCodes.Read(new string('a', 64)).Should().NotBeNull();
        StripeErrorCodes.Read(new string('a', 65)).Should().BeNull();
    }
}
