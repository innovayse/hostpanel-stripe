using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary>The one table of payment method types: Stripe's words, what is offered, stored and charged where.</summary>
public sealed class StripeMethodTypesTests
{
    /// <summary>A word of a type the plugin names is read as that type, and any other word is read as other.</summary>
    /// <param name="word">Stripe's word, or null.</param>
    /// <param name="expected">The name of the expected type.</param>
    [Theory]
    [InlineData("card", nameof(StripePaymentMethodType.Card))]
    [InlineData("sepa_debit", nameof(StripePaymentMethodType.SepaDebit))]
    [InlineData("bacs_debit", nameof(StripePaymentMethodType.BacsDebit))]
    [InlineData("us_bank_account", nameof(StripePaymentMethodType.Other))]
    [InlineData("CARD", nameof(StripePaymentMethodType.Other))]
    [InlineData("", nameof(StripePaymentMethodType.Other))]
    [InlineData(null, nameof(StripePaymentMethodType.Other))]
    public void Parse_ReadsTheWordsOfTheNamedTypes(string? word, string expected)
    {
        StripeMethodTypes.Parse(word).Should().Be(Enum.Parse<StripePaymentMethodType>(expected));
    }

    /// <summary>The word of a type is the word that reads back as that type, and other has no word.</summary>
    [Fact]
    public void Word_IsTheInverseOfParse()
    {
        foreach (var type in StripeMethodTypes.Offered)
        {
            StripeMethodTypes.Parse(StripeMethodTypes.Word(type)).Should().Be(type);
        }

        var act = () => StripeMethodTypes.Word(StripePaymentMethodType.Other);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>A Checkout page may offer a card and both debits; only a card and SEPA are stored.</summary>
    [Fact]
    public void OfferedAndStorable_ListTheTypesOfEachUse()
    {
        StripeMethodTypes.Offered.Should().Equal(
            StripePaymentMethodType.Card, StripePaymentMethodType.SepaDebit, StripePaymentMethodType.BacsDebit);
        StripeMethodTypes.Storable.Should().Equal(StripePaymentMethodType.Card, StripePaymentMethodType.SepaDebit);
        StripeMethodTypes.IsStorable(StripePaymentMethodType.BacsDebit).Should().BeFalse();
        StripeMethodTypes.IsStorable(StripePaymentMethodType.Other).Should().BeFalse();
        StripeMethodTypes.IsOffered("bacs_debit").Should().BeTrue();
        StripeMethodTypes.IsOffered("bitcoin").Should().BeFalse();
    }

    /// <summary>A card is charged in any currency, SEPA only in euro, and nothing else is charged.</summary>
    /// <param name="type">The name of the type.</param>
    /// <param name="currency">The currency.</param>
    /// <param name="expected">Whether it can be charged.</param>
    [Theory]
    [InlineData(nameof(StripePaymentMethodType.Card), "USD", true)]
    [InlineData(nameof(StripePaymentMethodType.Card), "EUR", true)]
    [InlineData(nameof(StripePaymentMethodType.SepaDebit), "EUR", true)]
    [InlineData(nameof(StripePaymentMethodType.SepaDebit), "USD", false)]
    [InlineData(nameof(StripePaymentMethodType.BacsDebit), "GBP", false)]
    [InlineData(nameof(StripePaymentMethodType.Other), "EUR", false)]
    public void CanCharge_FollowsTheCurrencyOfEachDebit(string type, string currency, bool expected)
    {
        StripeMethodTypes.CanCharge(Enum.Parse<StripePaymentMethodType>(type), currency).Should().Be(expected);
    }
}
