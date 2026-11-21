using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The choices the administrator makes for every Checkout Session the plugin opens, read once from the settings and
/// already cleaned to what Stripe accepts, so a bad setting never turns into a refused session.
/// </summary>
/// <param name="AutomaticTax">
/// Whether Stripe Tax calculates the tax and Stripe creates an invoice for the payment, so the payer gets a tax-correct
/// receipt. The amount charged stays the host's invoice total, because the line item is priced tax inclusive.
/// </param>
/// <param name="ThreeDSecure">How hard a card payment asks the payer to authenticate.</param>
/// <param name="StatementDescriptorSuffix">The text added to the statement descriptor of a card payment; null for none.</param>
/// <param name="PaymentMethodTypes">The payment method types Checkout offers; empty lets Stripe choose from the dashboard settings.</param>
internal sealed record StripeCheckoutOptions(
    bool AutomaticTax,
    StripeThreeDSecure ThreeDSecure,
    string? StatementDescriptorSuffix,
    IReadOnlyList<string> PaymentMethodTypes)
{
    /// <summary>The longest statement descriptor suffix Stripe accepts.</summary>
    public const int MaxSuffixLength = 22;

    /// <summary>The setting text that asks for authentication on every card.</summary>
    private const string AnyText = "any";

    /// <summary>The characters Stripe refuses in a statement descriptor suffix.</summary>
    private static readonly char[] RefusedSuffixCharacters = ['<', '>', '\\', '\'', '"', '*'];

    /// <summary>Gets the options of an instance whose settings are all blank.</summary>
    public static StripeCheckoutOptions Default { get; } = new(false, StripeThreeDSecure.Automatic, null, []);

    /// <summary>Reads the options out of the raw setting values.</summary>
    /// <param name="automaticTax">The <c>automatic_tax</c> setting; <c>true</c> turns it on, anything else leaves it off.</param>
    /// <param name="threeDSecure">The <c>three_d_secure</c> setting; <c>any</c> asks for authentication, anything else is Stripe's default.</param>
    /// <param name="statementDescriptorSuffix">The <c>statement_descriptor_suffix</c> setting, or null.</param>
    /// <param name="paymentMethodTypes">The <c>payment_method_types</c> setting: types separated by commas, or null.</param>
    /// <returns>The options, with every value cleaned to what Stripe accepts.</returns>
    public static StripeCheckoutOptions FromSettings(
        string? automaticTax, string? threeDSecure, string? statementDescriptorSuffix, string? paymentMethodTypes)
    {
        var types = (paymentMethodTypes ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(type => type.ToLowerInvariant())
            .Where(StripeMethodTypes.IsOffered)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return new StripeCheckoutOptions(
            bool.TryParse(automaticTax, out var enabled) && enabled,
            string.Equals(threeDSecure?.Trim(), AnyText, StringComparison.OrdinalIgnoreCase)
                ? StripeThreeDSecure.Any
                : StripeThreeDSecure.Automatic,
            CleanSuffix(statementDescriptorSuffix),
            types);
    }

    /// <summary>
    /// Tells which payment method types a payer may save on Stripe's setup page: a card always, and SEPA Direct Debit
    /// when the setting offers it and the instance charges in the currency it is charged in.
    /// </summary>
    /// <param name="currency">The upper-case alpha code of the currency this instance charges in.</param>
    /// <returns>The types, in the order they are sent to Stripe.</returns>
    public IReadOnlyList<StripePaymentMethodType> SavedMethodTypes(string currency)
    {
        return StripeMethodTypes.Storable
            .Where(type => type == StripePaymentMethodType.Card
                || (PaymentMethodTypes.Contains(StripeMethodTypes.Word(type), StringComparer.Ordinal)
                    && StripeMethodTypes.CanCharge(type, currency)))
            .ToArray();
    }

    /// <summary>Builds the text that stands for these options inside an idempotency key.</summary>
    /// <returns>A text that differs whenever any option differs, so a changed setting never reuses an earlier key.</returns>
    public string Fingerprint()
    {
        return string.Join(
            '|', AutomaticTax, ThreeDSecure, StatementDescriptorSuffix ?? string.Empty, string.Join(',', PaymentMethodTypes));
    }

    /// <summary>Cleans a statement descriptor suffix to what Stripe accepts.</summary>
    /// <param name="value">The raw setting, or null.</param>
    /// <returns>The suffix with the refused characters removed and cut to the limit; null when no letter is left, which Stripe requires.</returns>
    private static string? CleanSuffix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var kept = new string(value.Where(character => !RefusedSuffixCharacters.Contains(character) && !char.IsControl(character)).ToArray());
        var suffix = StripeText.Truncate(kept.Trim(), MaxSuffixLength).Trim();
        return suffix.Any(char.IsAsciiLetter) ? suffix : null;
    }
}
