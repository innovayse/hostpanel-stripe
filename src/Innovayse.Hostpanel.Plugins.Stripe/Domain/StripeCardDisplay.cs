namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// Turns the card members Stripe reports into what the host shows. A word Stripe sends is shown only when it is in a
/// table here, so no text taken from an answer reaches the payer.
/// </summary>
internal static class StripeCardDisplay
{
    /// <summary>The number of digits a last four has.</summary>
    private const int Last4Length = 4;

    /// <summary>The first year a card expiry may name.</summary>
    private const int FirstExpiryYear = 2000;

    /// <summary>The last year a card expiry may name.</summary>
    private const int LastExpiryYear = 2200;

    /// <summary>Stripe's card brand words and how the host shows each one.</summary>
    private static readonly Dictionary<string, string> BrandNames = new(StringComparer.Ordinal)
    {
        ["visa"] = "Visa",
        ["mastercard"] = "Mastercard",
        ["amex"] = "American Express",
        ["diners"] = "Diners Club",
        ["discover"] = "Discover",
        ["jcb"] = "JCB",
        ["unionpay"] = "UnionPay",
        ["cartes_bancaires"] = "Cartes Bancaires",
        ["eftpos_au"] = "EFTPOS",
    };

    /// <summary>Gets the display name of a card brand.</summary>
    /// <param name="word">Stripe's <c>card.brand</c>, or null.</param>
    /// <returns>The display name, or null for a word the table does not hold (including <c>unknown</c>).</returns>
    public static string? Brand(string? word)
    {
        return word is not null && BrandNames.TryGetValue(word, out var name) ? name : null;
    }

    /// <summary>Reads the last four digits of a card.</summary>
    /// <param name="text">Stripe's <c>card.last4</c>, or null.</param>
    /// <returns>The text when it is exactly four digits; otherwise null.</returns>
    public static string? Last4(string? text)
    {
        return text is { Length: Last4Length } && text.All(char.IsAsciiDigit) ? text : null;
    }

    /// <summary>Tells whether a month and a year can be the expiry of a card.</summary>
    /// <param name="month">The month, 1 to 12.</param>
    /// <param name="year">The four digit year.</param>
    /// <returns><see langword="true"/> when both are in range.</returns>
    public static bool IsExpiry(long month, long year)
    {
        return month is >= 1 and <= 12 && year is >= FirstExpiryYear and <= LastExpiryYear;
    }
}
