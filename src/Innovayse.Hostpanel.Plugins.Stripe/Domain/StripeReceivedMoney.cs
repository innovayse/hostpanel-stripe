using System.Diagnostics.CodeAnalysis;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The money Stripe states it took, in the form the host checks against an invoice. Both the Checkout payment and the
/// off session charge are reported as taken only through <see cref="TryRead"/>, so the rule is written once.
/// </summary>
/// <param name="AmountMinor">The amount in ISO 4217 minor units; above zero.</param>
/// <param name="CurrencyNumeric">The ISO 4217 numeric code of a currency the plugin offers.</param>
internal sealed record StripeReceivedMoney(long AmountMinor, string CurrencyNumeric)
{
    /// <summary>The reason given when Stripe states no currency this plugin offers.</summary>
    private const string CurrencyUnknown = "the received currency is missing or unknown";

    /// <summary>The reason given when Stripe states no positive amount.</summary>
    private const string AmountNotPositive = "the received amount is missing or not positive";

    /// <summary>Reads the amount and currency Stripe states for a payment it calls taken.</summary>
    /// <param name="currency">The currency as Stripe states it, or null.</param>
    /// <param name="stripeAmount">The amount in Stripe's units, or null.</param>
    /// <param name="money">The money when the result is <see langword="true"/>; otherwise null.</param>
    /// <param name="rejection">
    /// A fixed reason, never text taken from Stripe's answer, when the result is <see langword="false"/>; otherwise
    /// null.
    /// </param>
    /// <returns>
    /// <see langword="false"/> when the currency is missing or not offered, or the amount is missing, not a whole
    /// number of the host's minor units, or not above zero.
    /// </returns>
    public static bool TryRead(
        string? currency,
        long? stripeAmount,
        [NotNullWhen(true)] out StripeReceivedMoney? money,
        [NotNullWhen(false)] out string? rejection)
    {
        money = null;
        rejection = null;
        if (currency is null || !StripeCurrency.TryGetNumeric(currency, out var numeric))
        {
            rejection = CurrencyUnknown;
            return false;
        }

        var amountMinor = stripeAmount is { } amount ? StripeAmount.ToMinorUnits(amount, currency) : null;
        if (amountMinor is not > 0)
        {
            rejection = AmountNotPositive;
            return false;
        }

        money = new StripeReceivedMoney(amountMinor.Value, numeric);
        return true;
    }
}
