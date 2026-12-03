namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The shapes of the identifiers the plugin accepts from the host, from an import and from Stripe's answers. An
/// identifier is put into a request path or a search query, so a value of any other shape is refused before a request
/// is made: it cannot alter the path, and it cannot break out of a query.
/// </summary>
internal static class StripeIds
{
    /// <summary>The prefix of a customer id.</summary>
    private const string CustomerPrefix = "cus_";

    /// <summary>The prefix of a payment method id.</summary>
    private const string PaymentMethodPrefix = "pm_";

    /// <summary>The prefix of a PaymentIntent id.</summary>
    private const string PaymentIntentPrefix = "pi_";

    /// <summary>The prefix of a Checkout Session id.</summary>
    private const string CheckoutSessionPrefix = "cs_";

    /// <summary>The prefix of a refund id.</summary>
    private const string RefundPrefix = "re_";

    /// <summary>The most characters of an id after its prefix; Stripe's ids are well below it.</summary>
    private const int MaxIdBodyLength = 200;

    /// <summary>The most characters of a client reference.</summary>
    private const int MaxClientReferenceLength = 128;

    /// <summary>The most characters of an idempotency key the host creates.</summary>
    private const int MaxChargeKeyLength = 64;

    /// <summary>
    /// Tells whether a value is a customer id (<c>cus_</c> and then letters, digits and underscores).
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a customer id.</returns>
    public static bool IsCustomer(string? value)
    {
        return HasShape(value, CustomerPrefix);
    }

    /// <summary>
    /// Tells whether a value is a payment method id (<c>pm_</c> and then letters, digits and underscores).
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a payment method id.</returns>
    public static bool IsPaymentMethod(string? value)
    {
        return HasShape(value, PaymentMethodPrefix);
    }

    /// <summary>
    /// Tells whether a value is a PaymentIntent id (<c>pi_</c> and then letters, digits and underscores).
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a PaymentIntent id.</returns>
    public static bool IsPaymentIntent(string? value)
    {
        return HasShape(value, PaymentIntentPrefix);
    }

    /// <summary>
    /// Tells whether a value is a refund id (<c>re_</c> and then letters, digits and underscores).
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a refund id.</returns>
    public static bool IsRefund(string? value)
    {
        return HasShape(value, RefundPrefix);
    }

    /// <summary>
    /// Tells whether a value is a Checkout Session id (<c>cs_</c> and then letters, digits and underscores).
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a Checkout Session id.</returns>
    public static bool IsCheckoutSession(string? value)
    {
        return HasShape(value, CheckoutSessionPrefix);
    }

    /// <summary>
    /// Tells whether a value is a client reference the plugin can look a customer up by: 1 to 128 letters, digits and
    /// the characters <c>. _ : -</c>, so it needs no escaping in a Stripe search query.
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a usable client reference.</returns>
    public static bool IsClientReference(string? value)
    {
        return !string.IsNullOrEmpty(value)
            && value.Length <= MaxClientReferenceLength
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-');
    }

    /// <summary>
    /// Tells whether a value is an idempotency key as the host creates it: 1 to 64 visible ASCII characters, no space.
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a usable idempotency key.</returns>
    public static bool IsChargeKey(string? value)
    {
        return !string.IsNullOrEmpty(value)
            && value.Length <= MaxChargeKeyLength
            && value.All(c => c is >= '!' and <= '~');
    }

    /// <summary>
    /// Tells whether an idempotency key can be put into a Stripe search query as it is: it is a usable key (see
    /// <see cref="IsChargeKey"/>) with no quote and no backslash. Stripe documents escaping a quote with a backslash
    /// but not escaping the backslash itself, so a key with any of the three is never put into a query.
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> for a usable key that needs no escaping in a search query.</returns>
    public static bool IsSearchableChargeKey(string? value)
    {
        return value is not null && IsChargeKey(value) && value.All(c => c is not ('\'' or '"' or '\\'));
    }

    /// <summary>Tells whether a value is a prefix followed by 1 to 200 letters, digits and underscores.</summary>
    /// <param name="value">The value to check.</param>
    /// <param name="prefix">The prefix the id kind starts with.</param>
    /// <returns><see langword="true"/> when the value has that shape.</returns>
    private static bool HasShape(string? value, string prefix)
    {
        if (value is null || !value.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var body = value.AsSpan(prefix.Length);
        if (body.Length is 0 or > MaxIdBodyLength)
        {
            return false;
        }

        foreach (var c in body)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return true;
    }
}
