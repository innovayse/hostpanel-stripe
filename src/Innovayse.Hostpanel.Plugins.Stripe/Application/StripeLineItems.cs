using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Decides what lines a Checkout Session carries. The host's invoice lines are used so the hosted page and the Stripe
/// invoice are itemised, but only when they can be written exactly: the total the payer pays is always the host's
/// amount, so lines that do not add up to it, or that Stripe cannot take, are not used and the session keeps its one
/// line named by the payment's description.
/// </summary>
internal static class StripeLineItems
{
    /// <summary>The longest product name Stripe accepts on a line item.</summary>
    public const int MaxNameLength = 250;

    /// <summary>The most line items Stripe accepts on a payment mode Checkout Session.</summary>
    public const int MaxItems = 100;

    /// <summary>Chooses the lines of a session.</summary>
    /// <param name="lines">The lines of the invoice the host sent; null or empty when it sent none.</param>
    /// <param name="productName">The name of the single line used when the invoice lines cannot be.</param>
    /// <param name="amount">The amount to be charged, in Stripe's units for <paramref name="currency"/>.</param>
    /// <param name="currency">The alpha code of the currency, any case.</param>
    /// <returns>
    /// One item per invoice line when every line is usable and the lines add up to <paramref name="amount"/> exactly;
    /// otherwise one item for the whole amount.
    /// </returns>
    public static IReadOnlyList<StripeLineItem> Choose(
        IReadOnlyList<PaymentInvoiceLine>? lines, string productName, long amount, string currency)
    {
        return TryFromInvoice(lines, amount, currency) ?? [Whole(productName, amount)];
    }

    /// <summary>
    /// Builds the text that stands for the lines of a session inside an idempotency key. The single line that carries
    /// the whole amount stands for nothing: its body is the one every earlier release sent, so its key must stay
    /// what it was and a retry across an upgrade opens no second session.
    /// </summary>
    /// <param name="items">The lines of the session.</param>
    /// <param name="productName">The name of the single line used when the invoice lines cannot be.</param>
    /// <param name="amount">The amount to be charged, in Stripe's units.</param>
    /// <returns>
    /// An empty text for the single line of the whole amount, otherwise a text that differs whenever a name, a price
    /// or a quantity differs.
    /// </returns>
    public static string Fingerprint(IReadOnlyList<StripeLineItem> items, string productName, long amount)
    {
        if (items is [var only] && only == Whole(productName, amount))
        {
            return string.Empty;
        }

        return string.Join(
            ';', items.Select(item => $"{item.Name.Length}:{item.Name}|{item.UnitAmount}x{item.Quantity}"));
    }

    /// <summary>Builds the one line that carries the whole amount.</summary>
    /// <param name="productName">The name of the line.</param>
    /// <param name="amount">The amount to be charged, in Stripe's units.</param>
    /// <returns>The line, with a quantity of one.</returns>
    private static StripeLineItem Whole(string productName, long amount)
    {
        return new StripeLineItem(productName, amount, 1);
    }

    /// <summary>Writes the invoice lines in Stripe's units and checks them against the amount.</summary>
    /// <param name="lines">The lines of the invoice, or null.</param>
    /// <param name="amount">The amount to be charged, in Stripe's units.</param>
    /// <param name="currency">The alpha code of the currency.</param>
    /// <returns>The items, or null when there are none or any of them cannot be used.</returns>
    private static List<StripeLineItem>? TryFromInvoice(
        IReadOnlyList<PaymentInvoiceLine>? lines, long amount, string currency)
    {
        if (lines is not { Count: > 0 and <= MaxItems })
        {
            return null;
        }

        var items = new List<StripeLineItem>(lines.Count);
        var sum = 0L;
        try
        {
            foreach (var line in lines)
            {
                var item = TryRead(line, currency);
                if (item is null)
                {
                    return null;
                }

                items.Add(item);
                sum = checked(sum + checked(item.UnitAmount * item.Quantity));
            }
        }
        catch (OverflowException)
        {
            return null;
        }

        return sum == amount ? items : null;
    }

    /// <summary>Reads one invoice line.</summary>
    /// <param name="line">The line.</param>
    /// <param name="currency">The alpha code of the currency.</param>
    /// <returns>
    /// The item, or null when the line has no description, a quantity that is not a whole number of at least one, a
    /// price that is not above zero or one Stripe cannot take in this currency.
    /// </returns>
    private static StripeLineItem? TryRead(PaymentInvoiceLine line, string currency)
    {
        if (string.IsNullOrWhiteSpace(line.Description)
            || line.UnitAmountMinor <= 0
            || line.Quantity < 1
            || line.Quantity != decimal.Truncate(line.Quantity)
            || line.Quantity > long.MaxValue)
        {
            return null;
        }

        try
        {
            return new StripeLineItem(
                StripeText.Truncate(line.Description.Trim(), MaxNameLength),
                StripeAmount.ToStripe(line.UnitAmountMinor, currency),
                (long)line.Quantity);
        }
        catch (ArgumentOutOfRangeException)
        {
            // A price Stripe cannot take in this currency without changing it is not itemised, never rounded.
            return null;
        }
    }
}
