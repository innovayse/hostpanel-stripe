using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Application;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>
/// The choice of the lines of a Checkout Session: the invoice lines are used only when they add up to the amount
/// exactly and Stripe can take every one, and otherwise the session keeps its one line for the whole amount.
/// </summary>
public sealed class StripeLineItemsTests
{
    /// <summary>The single line the session falls back to.</summary>
    private static readonly StripeLineItem Single = new("Invoice #7", 3000, 1);

    /// <summary>Chooses the lines for an amount in dollars.</summary>
    /// <param name="amount">The amount in Stripe's units.</param>
    /// <param name="lines">The invoice lines, or null.</param>
    /// <returns>The chosen items.</returns>
    private static IReadOnlyList<StripeLineItem> Choose(long amount, params PaymentInvoiceLine[]? lines)
    {
        return StripeLineItems.Choose(lines, "Invoice #7", amount, "USD");
    }

    /// <summary>Lines that add up to the amount become one item each, in Stripe's units.</summary>
    [Fact]
    public void Choose_LinesThatAddUp_BecomeOneItemEach()
    {
        var items = Choose(
            3000, new PaymentInvoiceLine("Hosting", 2, 1000), new PaymentInvoiceLine("  Domain  ", 1, 1000));

        items.Should().Equal(new StripeLineItem("Hosting", 1000, 2), new StripeLineItem("Domain", 1000, 1));
    }

    /// <summary>A currency Stripe prices in hundredths has every line converted before the sum is checked.</summary>
    [Fact]
    public void Choose_ACurrencyOfAnOddUnit_ConvertsEveryLine()
    {
        var items = StripeLineItems.Choose([new PaymentInvoiceLine("Hosting", 3, 100)], "Invoice", 30000, "ISK");

        items.Should().Equal(new StripeLineItem("Hosting", 10000, 3));
    }

    /// <summary>No lines at all keep the single line.</summary>
    [Fact]
    public void Choose_NoLines_KeepsTheSingleLine()
    {
        StripeLineItems.Choose(null, "Invoice #7", 3000, "USD").Should().Equal(Single);
        StripeLineItems.Choose([], "Invoice #7", 3000, "USD").Should().Equal(Single);
    }

    /// <summary>
    /// Lines that do not add up to the amount, such as a credit the lines do not show, keep the single line.
    /// </summary>
    [Fact]
    public void Choose_LinesThatDoNotAddUp_KeepTheSingleLine()
    {
        Choose(3000, new PaymentInvoiceLine("Hosting", 1, 2000)).Should().Equal(Single);
    }

    /// <summary>
    /// A line with no description, a fractional or zero quantity or a price that is not above zero cannot be shown
    /// to the payer as written, so the single line is kept.
    /// </summary>
    /// <param name="description">The description of the line.</param>
    /// <param name="quantity">The quantity of the line.</param>
    /// <param name="unitAmount">The unit price in minor units.</param>
    [Theory]
    [InlineData("", 1, 3000)]
    [InlineData("  ", 1, 3000)]
    [InlineData("Hosting", 0, 3000)]
    [InlineData("Hosting", 1.5, 2000)]
    [InlineData("Hosting", 1, 0)]
    [InlineData("Hosting", 1, -3000)]
    public void Choose_AnUnusableLine_KeepsTheSingleLine(string description, double quantity, long unitAmount)
    {
        Choose(3000, new PaymentInvoiceLine(description, (decimal)quantity, unitAmount)).Should().Equal(Single);
    }

    /// <summary>A price that overflows when multiplied is not itemised.</summary>
    [Fact]
    public void Choose_APriceThatOverflows_KeepsTheSingleLine()
    {
        Choose(3000, new PaymentInvoiceLine("Hosting", 3, long.MaxValue)).Should().Equal(Single);
    }

    /// <summary>A price a three decimal currency cannot take without rounding is not itemised, never rounded.</summary>
    [Fact]
    public void Choose_APriceStripeCannotTakeInTheCurrency_KeepsTheSingleLine()
    {
        var items = StripeLineItems.Choose([new PaymentInvoiceLine("Hosting", 1, 1005)], "Invoice", 1000, "KWD");

        items.Should().Equal(new StripeLineItem("Invoice", 1000, 1));
    }

    /// <summary>More lines than Stripe takes keep the single line; exactly the most it takes are itemised.</summary>
    [Fact]
    public void Choose_MoreLinesThanStripeTakes_KeepTheSingleLine()
    {
        var lines = (int count) => Enumerable.Range(0, count)
            .Select(index => new PaymentInvoiceLine("Item " + index, 1, 10))
            .ToList();

        StripeLineItems.Choose(lines(StripeLineItems.MaxItems), "Invoice", 1000, "USD")
            .Should().HaveCount(StripeLineItems.MaxItems);
        StripeLineItems.Choose(lines(StripeLineItems.MaxItems + 1), "Invoice", 1010, "USD")
            .Should().ContainSingle().Which.Name.Should().Be("Invoice");
    }

    /// <summary>A long description is cut to the length Stripe accepts.</summary>
    [Fact]
    public void Choose_ALongDescription_IsCutToTheLimit()
    {
        var items = Choose(3000, new PaymentInvoiceLine(new string('a', 400), 1, 3000));

        items.Should().ContainSingle().Which.Name.Should().HaveLength(StripeLineItems.MaxNameLength);
    }

    /// <summary>The fingerprint differs whenever a name, a price or a quantity differs.</summary>
    [Fact]
    public void Fingerprint_DiffersWhenALineDiffers()
    {
        var baseline = Fingerprint(new StripeLineItem("A", 10, 2));

        Fingerprint(new StripeLineItem("B", 10, 2)).Should().NotBe(baseline);
        Fingerprint(new StripeLineItem("A", 11, 2)).Should().NotBe(baseline);
        Fingerprint(new StripeLineItem("A", 10, 3)).Should().NotBe(baseline);
        Fingerprint(new StripeLineItem("A", 10, 2)).Should().Be(baseline);
    }

    /// <summary>
    /// The single line that carries the whole amount under the payment's name stands for nothing, so its key stays what
    /// an earlier release computed; any other line, itemised or not, stands for something.
    /// </summary>
    [Fact]
    public void Fingerprint_TheSingleLineOfTheWholeAmount_IsEmpty()
    {
        Fingerprint(Single).Should().BeEmpty();
        Fingerprint(new StripeLineItem("Invoice #7", 3000, 2)).Should().NotBeEmpty();
        Fingerprint(new StripeLineItem("Hosting", 3000, 1)).Should().NotBeEmpty();
        Fingerprint(Single, Single).Should().NotBeEmpty();
    }

    /// <summary>Builds the fingerprint of lines for the payment the tests use.</summary>
    /// <param name="items">The lines of the session.</param>
    /// <returns>The fingerprint.</returns>
    private static string Fingerprint(params StripeLineItem[] items)
    {
        return StripeLineItems.Fingerprint(items, "Invoice #7", 3000);
    }
}
