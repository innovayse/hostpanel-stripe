using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary><see cref="StripeText"/>: free text is cut to the length Stripe accepts.</summary>
public sealed class StripeTextTests
{
    /// <summary>A text within the limit is unchanged and one beyond it is cut.</summary>
    [Fact]
    public void Truncate_CutsOnlyWhatIsTooLong()
    {
        StripeText.Truncate("abc", 5).Should().Be("abc");
        StripeText.Truncate("abcde", 5).Should().Be("abcde");
        StripeText.Truncate("abcdef", 5).Should().Be("abcde");
    }

    /// <summary>An optional text is trimmed and cut, and nothing but white space becomes null.</summary>
    [Fact]
    public void Clean_TrimsCutsAndDropsBlankText()
    {
        StripeText.Clean("  Ann  ", 10).Should().Be("Ann");
        StripeText.Clean("abcdefgh", 3).Should().Be("abc");
        StripeText.Clean("   ", 10).Should().BeNull();
        StripeText.Clean(null, 10).Should().BeNull();
    }
}
