using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary>The cleaning of the Checkout settings: whatever the administrator saved, only what Stripe accepts is sent.</summary>
public sealed class StripeCheckoutOptionsTests
{
    /// <summary>Blank settings keep Stripe's own behaviour.</summary>
    [Fact]
    public void FromSettings_BlankSettingsKeepStripesDefaults()
    {
        var options = StripeCheckoutOptions.FromSettings(null, null, null, null);

        options.Should().BeEquivalentTo(StripeCheckoutOptions.Default);
        options.AutomaticTax.Should().BeFalse();
        options.ThreeDSecure.Should().Be(StripeThreeDSecure.Automatic);
        options.StatementDescriptorSuffix.Should().BeNull();
        options.PaymentMethodTypes.Should().BeEmpty();
    }

    /// <summary>Automatic tax turns on only for the word true, in any case.</summary>
    /// <param name="value">The saved text.</param>
    /// <param name="expected">Whether the option is on.</param>
    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    [InlineData("", false)]
    public void FromSettings_AutomaticTaxIsOnOnlyForTrue(string value, bool expected)
    {
        StripeCheckoutOptions.FromSettings(value, null, null, null).AutomaticTax.Should().Be(expected);
    }

    /// <summary>Authentication on every card is asked for by the word any, and any other text is Stripe's default.</summary>
    /// <param name="value">The saved text.</param>
    /// <param name="expected">The name of the expected authentication choice.</param>
    [Theory]
    [InlineData("any", nameof(StripeThreeDSecure.Any))]
    [InlineData(" ANY ", nameof(StripeThreeDSecure.Any))]
    [InlineData("automatic", nameof(StripeThreeDSecure.Automatic))]
    [InlineData("always", nameof(StripeThreeDSecure.Automatic))]
    public void FromSettings_ThreeDSecureAnyIsRecognised(string value, string expected)
    {
        StripeCheckoutOptions.FromSettings(null, value, null, null).ThreeDSecure
            .Should().Be(Enum.Parse<StripeThreeDSecure>(expected));
    }

    /// <summary>Payment method types are cut to the ones the plugin offers, once each, in lower case; the rest is dropped.</summary>
    [Fact]
    public void FromSettings_KeepsOnlyTheOfferedPaymentMethodTypes()
    {
        var options = StripeCheckoutOptions.FromSettings(null, null, null, "card, SEPA_DEBIT,card,bitcoin,,dashboard");

        options.PaymentMethodTypes.Should().Equal("card", "sepa_debit");
    }

    /// <summary>
    /// A payer may save a card always, and a SEPA bank account only when the setting offers it and the instance
    /// charges in euro; BACS Direct Debit is never saved.
    /// </summary>
    /// <param name="setting">The <c>payment_method_types</c> setting.</param>
    /// <param name="currency">The currency of the instance.</param>
    /// <param name="expected">The names of the expected types.</param>
    [Theory]
    [InlineData(null, "EUR", new[] { "Card" })]
    [InlineData("card", "EUR", new[] { "Card" })]
    [InlineData("card,sepa_debit", "EUR", new[] { "Card", "SepaDebit" })]
    [InlineData("card,sepa_debit", "USD", new[] { "Card" })]
    [InlineData("card,bacs_debit", "GBP", new[] { "Card" })]
    [InlineData("card,sepa_debit,bacs_debit", "EUR", new[] { "Card", "SepaDebit" })]
    public void SavedMethodTypes_FollowTheSettingAndTheCurrency(string? setting, string currency, string[] expected)
    {
        var options = StripeCheckoutOptions.FromSettings(null, null, null, setting);

        options.SavedMethodTypes(currency).Select(type => type.ToString()).Should().Equal(expected);
    }

    /// <summary>The suffix loses the characters Stripe refuses, is cut to its limit and is dropped when no letter is left.</summary>
    /// <param name="value">The saved text.</param>
    /// <param name="expected">The suffix sent to Stripe.</param>
    [Theory]
    [InlineData("INVOICE", "INVOICE")]
    [InlineData("  Hosting 7  ", "Hosting 7")]
    [InlineData("A<B>C*D\"E'F\\G", "ABCDEFG")]
    [InlineData("1234 5678", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void FromSettings_CleansTheStatementDescriptorSuffix(string? value, string? expected)
    {
        StripeCheckoutOptions.FromSettings(null, null, value, null).StatementDescriptorSuffix.Should().Be(expected);
    }

    /// <summary>A suffix longer than Stripe allows is cut, without a trailing space.</summary>
    [Fact]
    public void FromSettings_CutsTheSuffixToTheLimit()
    {
        var suffix = StripeCheckoutOptions.FromSettings(null, null, "ABCDEFGHIJKLMNOPQRSTU VWXYZ", null).StatementDescriptorSuffix;

        suffix.Should().Be("ABCDEFGHIJKLMNOPQRSTU");
        suffix!.Length.Should().BeLessThanOrEqualTo(StripeCheckoutOptions.MaxSuffixLength);
    }

    /// <summary>The fingerprint differs whenever any option differs, so a changed setting never reuses an idempotency key.</summary>
    [Fact]
    public void Fingerprint_DiffersWhenAnyOptionDiffers()
    {
        var baseline = StripeCheckoutOptions.FromSettings("true", "any", "ABC", "card").Fingerprint();

        StripeCheckoutOptions.FromSettings("false", "any", "ABC", "card").Fingerprint().Should().NotBe(baseline);
        StripeCheckoutOptions.FromSettings("true", "automatic", "ABC", "card").Fingerprint().Should().NotBe(baseline);
        StripeCheckoutOptions.FromSettings("true", "any", "ABD", "card").Fingerprint().Should().NotBe(baseline);
        StripeCheckoutOptions.FromSettings("true", "any", "ABC", "card,sepa_debit").Fingerprint().Should().NotBe(baseline);
        StripeCheckoutOptions.FromSettings("true", "any", "ABC", "card").Fingerprint().Should().Be(baseline);
    }
}
