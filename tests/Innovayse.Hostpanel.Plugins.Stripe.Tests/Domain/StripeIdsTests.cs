using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary>
/// <see cref="StripeIds"/>: only an id of the exact shape may reach a request path or a search query.
/// </summary>
public sealed class StripeIdsTests
{
    /// <summary>Real looking ids are accepted by the check of their own kind.</summary>
    [Fact]
    public void Ids_OfTheRightKind_AreAccepted()
    {
        StripeIds.IsCustomer("cus_Abc123_x").Should().BeTrue();
        StripeIds.IsPaymentMethod("pm_1Abc23").Should().BeTrue();
        StripeIds.IsPaymentIntent("pi_3Abc23").Should().BeTrue();
        StripeIds.IsCheckoutSession("cs_test_a1B2").Should().BeTrue();
    }

    /// <summary>
    /// An id of another kind, or with a character that could alter a path, is refused by every check.
    /// </summary>
    /// <param name="value">A value that is no id of any kind.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("cus_")]
    [InlineData("pm_")]
    [InlineData("cus_a/b")]
    [InlineData("cus_a b")]
    [InlineData("cus_a?x=1")]
    [InlineData("cus_a..%2f")]
    [InlineData("CUS_abc")]
    [InlineData("xcus_abc")]
    public void Ids_WithAWrongShape_AreRefused(string? value)
    {
        StripeIds.IsCustomer(value).Should().BeFalse();
        StripeIds.IsPaymentMethod(value).Should().BeFalse();
        StripeIds.IsPaymentIntent(value).Should().BeFalse();
        StripeIds.IsCheckoutSession(value).Should().BeFalse();
    }

    /// <summary>
    /// A customer id is not accepted as a payment method, so an import cannot swap one for the other.
    /// </summary>
    [Fact]
    public void Ids_OfAnotherKind_AreRefused()
    {
        StripeIds.IsPaymentMethod("cus_abc").Should().BeFalse();
        StripeIds.IsCustomer("pm_abc").Should().BeFalse();
        StripeIds.IsPaymentIntent("cs_abc").Should().BeFalse();
    }

    /// <summary>An id longer than the limit after its prefix is refused, and one at the limit is accepted.</summary>
    [Fact]
    public void Ids_AreBoundedInLength()
    {
        StripeIds.IsCustomer("cus_" + new string('a', 200)).Should().BeTrue();
        StripeIds.IsCustomer("cus_" + new string('a', 201)).Should().BeFalse();
    }

    /// <summary>A client reference of letters, digits and the allowed punctuation is accepted.</summary>
    [Fact]
    public void IsClientReference_AcceptsAPlainReference()
    {
        StripeIds.IsClientReference("client-7").Should().BeTrue();
        StripeIds.IsClientReference("a.b_c:d-9").Should().BeTrue();
        StripeIds.IsClientReference(new string('a', 128)).Should().BeTrue();
    }

    /// <summary>
    /// A reference with a quote, a backslash, a space or non ASCII text could break out of a search query and is
    /// refused.
    /// </summary>
    /// <param name="value">A value that is no usable reference.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a'b")]
    [InlineData("a\"b")]
    [InlineData("a\\b")]
    [InlineData("a b")]
    [InlineData("աբ")]
    public void IsClientReference_RefusesWhatCouldBreakAQuery(string? value)
    {
        StripeIds.IsClientReference(value).Should().BeFalse();
    }

    /// <summary>A reference longer than 128 characters is refused.</summary>
    [Fact]
    public void IsClientReference_RefusesAReferenceThatIsTooLong()
    {
        StripeIds.IsClientReference(new string('a', 129)).Should().BeFalse();
    }

    /// <summary>
    /// A key of visible ASCII up to 64 characters is accepted; blank, spaced, longer or non ASCII keys are not.
    /// </summary>
    [Fact]
    public void IsChargeKey_AcceptsVisibleAsciiUpToSixtyFourCharacters()
    {
        StripeIds.IsChargeKey("3f2a-9c").Should().BeTrue();
        StripeIds.IsChargeKey(new string('k', 64)).Should().BeTrue();
        StripeIds.IsChargeKey(new string('k', 65)).Should().BeFalse();
        StripeIds.IsChargeKey(null).Should().BeFalse();
        StripeIds.IsChargeKey(string.Empty).Should().BeFalse();
        StripeIds.IsChargeKey("a b").Should().BeFalse();
        StripeIds.IsChargeKey("ա").Should().BeFalse();
    }

    /// <summary>A usable key without a quote or a backslash can be put into a search query as it is.</summary>
    [Fact]
    public void IsSearchableChargeKey_AcceptsAKeyThatNeedsNoEscaping()
    {
        StripeIds.IsSearchableChargeKey("3f2a-9c").Should().BeTrue();
        StripeIds.IsSearchableChargeKey("a+b/c=d:e.f_g").Should().BeTrue();
        StripeIds.IsSearchableChargeKey(new string('k', 64)).Should().BeTrue();
    }

    /// <summary>
    /// A key with a quote or a backslash is never put into a query, and neither is a key that is no usable key at all.
    /// </summary>
    /// <param name="value">A value that cannot be put into a search query.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("a'b")]
    [InlineData("a\"b")]
    [InlineData("a\\b")]
    [InlineData("ա")]
    public void IsSearchableChargeKey_RefusesWhatNeedsEscapingOrIsNoKey(string? value)
    {
        StripeIds.IsSearchableChargeKey(value).Should().BeFalse();
    }

    /// <summary>A key longer than 64 characters is no usable key, so it is not searchable either.</summary>
    [Fact]
    public void IsSearchableChargeKey_RefusesAKeyThatIsTooLong()
    {
        StripeIds.IsSearchableChargeKey(new string('k', 65)).Should().BeFalse();
    }
}
