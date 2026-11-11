namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// Converts between the ISO 4217 minor units the host speaks and the integer amounts Stripe takes and reports.
/// Stripe departs from ISO 4217 for a few currencies, so every amount sent to or read from Stripe goes through
/// here and nowhere else.
/// </summary>
/// <remarks>
/// Stripe treats ISK and UGX as two-decimal currencies (the integer is the amount times 100, and must be a whole
/// multiple of 100), although ISO 4217 gives them no minor unit. For the three-decimal currencies Stripe supports
/// (BHD, JOD, KWD, OMR, TND) the integer is in thousandths but its last digit must be 0, so the amount is
/// effectively limited to two decimals. An amount that cannot be written that way is refused, never rounded.
/// </remarks>
internal static class StripeAmount
{
    /// <summary>Factor between the ISO minor unit and the integer Stripe uses for ISK and UGX.</summary>
    private const int TwoDecimalFactor = 100;

    /// <summary>Granularity of a three-decimal currency's amount on Stripe: the last digit must be 0.</summary>
    private const int ThreeDecimalStep = 10;

    /// <summary>Currencies ISO 4217 gives no minor unit but Stripe prices in hundredths.</summary>
    private static readonly HashSet<string> TwoDecimalOnStripe = new(StringComparer.OrdinalIgnoreCase)
    {
        "ISK", "UGX",
    };

    /// <summary>Three-decimal currencies whose Stripe amount must end in 0.</summary>
    private static readonly HashSet<string> ThreeDecimalOnStripe = new(StringComparer.OrdinalIgnoreCase)
    {
        "BHD", "JOD", "KWD", "OMR", "TND",
    };

    /// <summary>Converts an amount in ISO 4217 minor units to the integer Stripe expects.</summary>
    /// <param name="amountMinor">The amount in ISO 4217 minor units.</param>
    /// <param name="currency">The ISO 4217 alpha code, any case.</param>
    /// <returns>The amount in Stripe's units.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The amount cannot be written in Stripe's units without changing it: a three-decimal currency amount whose last
    /// digit is not 0, or an amount too large to multiply.
    /// </exception>
    public static long ToStripe(long amountMinor, string currency)
    {
        if (TwoDecimalOnStripe.Contains(currency))
        {
            try
            {
                return checked(amountMinor * TwoDecimalFactor);
            }
            catch (OverflowException)
            {
                throw new ArgumentOutOfRangeException(nameof(amountMinor), "The amount is too large to send to Stripe.");
            }
        }

        if (ThreeDecimalOnStripe.Contains(currency) && amountMinor % ThreeDecimalStep != 0)
        {
            // Stripe wants the last digit to be 0; rounding here would charge the payer a different amount than the invoice.
            throw new ArgumentOutOfRangeException(
                nameof(amountMinor), "Stripe takes this currency in whole hundredths, so the amount cannot end in a thousandth.");
        }

        return amountMinor;
    }

    /// <summary>Converts an integer amount Stripe reported to ISO 4217 minor units, as the host compares it with an invoice.</summary>
    /// <param name="stripeAmount">The amount in Stripe's units.</param>
    /// <param name="currency">The ISO 4217 alpha code, any case.</param>
    /// <returns>
    /// The amount in ISO 4217 minor units, or <see langword="null"/> when a two-decimal-on-Stripe currency (ISK, UGX)
    /// reports an amount that is not a whole multiple of 100: it is never rounded, a rounded sum is not the sum Stripe took.
    /// </returns>
    public static long? ToMinorUnits(long stripeAmount, string currency)
    {
        if (!TwoDecimalOnStripe.Contains(currency))
        {
            return stripeAmount;
        }

        return stripeAmount % TwoDecimalFactor == 0 ? stripeAmount / TwoDecimalFactor : null;
    }
}
