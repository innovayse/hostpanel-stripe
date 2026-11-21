using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The one table of the payment method types: Stripe's word for each, which ones a Checkout page offers, which ones are
/// saved and charged later, and the currency each debit is charged in. Nothing else in the plugin writes one of these
/// words.
/// </summary>
internal static class StripeMethodTypes
{
    /// <summary>The currency SEPA Direct Debit is charged in.</summary>
    private const string SepaCurrency = "EUR";

    /// <summary>Stripe's word for each type the plugin names.</summary>
    private static readonly Dictionary<StripePaymentMethodType, string> Words = new()
    {
        [StripePaymentMethodType.Card] = "card",
        [StripePaymentMethodType.SepaDebit] = "sepa_debit",
        [StripePaymentMethodType.BacsDebit] = "bacs_debit",
    };

    /// <summary>Gets the types a Checkout page may offer for a one-off payment.</summary>
    public static IReadOnlyList<StripePaymentMethodType> Offered { get; } =
        [StripePaymentMethodType.Card, StripePaymentMethodType.SepaDebit, StripePaymentMethodType.BacsDebit];

    /// <summary>
    /// Gets the types that are saved on a customer and charged later. BACS Direct Debit is left out: Stripe lists
    /// off session payments as unsupported for it.
    /// </summary>
    public static IReadOnlyList<StripePaymentMethodType> Storable { get; } =
        [StripePaymentMethodType.Card, StripePaymentMethodType.SepaDebit];

    /// <summary>Gets Stripe's word for a type.</summary>
    /// <param name="type">A type other than <see cref="StripePaymentMethodType.Other"/>.</param>
    /// <returns>The word, for example <c>sepa_debit</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The type has no word of its own.</exception>
    public static string Word(StripePaymentMethodType type)
    {
        return Words.TryGetValue(type, out var word)
            ? word
            : throw new ArgumentOutOfRangeException(nameof(type), type, "The type has no Stripe word.");
    }

    /// <summary>Reads Stripe's word for a type.</summary>
    /// <param name="word">The word, or null.</param>
    /// <returns>The type; <see cref="StripePaymentMethodType.Other"/> for a word the plugin does not know.</returns>
    public static StripePaymentMethodType Parse(string? word)
    {
        foreach (var (type, known) in Words)
        {
            if (string.Equals(word, known, StringComparison.Ordinal))
            {
                return type;
            }
        }

        return StripePaymentMethodType.Other;
    }

    /// <summary>Tells whether a type is one a Checkout page may offer.</summary>
    /// <param name="word">A word from the <c>payment_method_types</c> setting, in lower case.</param>
    /// <returns><see langword="true"/> for a word of an offered type.</returns>
    public static bool IsOffered(string word)
    {
        return Offered.Contains(Parse(word));
    }

    /// <summary>Tells whether a type is saved on a customer and charged later.</summary>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> for a storable type.</returns>
    public static bool IsStorable(StripePaymentMethodType type)
    {
        return Storable.Contains(type);
    }

    /// <summary>Tells whether a method of a type can be charged in a currency.</summary>
    /// <param name="type">The type.</param>
    /// <param name="currency">The upper-case alpha code of the currency charged.</param>
    /// <returns>
    /// <see langword="true"/> for a card in any currency and for SEPA Direct Debit in euro; otherwise
    /// <see langword="false"/>.
    /// </returns>
    public static bool CanCharge(StripePaymentMethodType type, string currency)
    {
        return type switch
        {
            StripePaymentMethodType.Card => true,
            StripePaymentMethodType.SepaDebit => string.Equals(currency, SepaCurrency, StringComparison.Ordinal),
            _ => false,
        };
    }
}
