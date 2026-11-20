namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>Cuts the free text sent to Stripe to the lengths Stripe accepts.</summary>
internal static class StripeText
{
    /// <summary>The longest e-mail address Stripe accepts.</summary>
    private const int MaxEmailLength = 512;

    /// <summary>Cuts a text to a length Stripe accepts.</summary>
    /// <param name="value">The text.</param>
    /// <param name="max">The longest length allowed.</param>
    /// <returns>The text, shortened when it was longer than <paramref name="max"/>.</returns>
    public static string Truncate(string value, int max)
    {
        return value.Length <= max ? value : value[..max];
    }

    /// <summary>Prepares an optional text for Stripe.</summary>
    /// <param name="value">The text, or null.</param>
    /// <param name="max">The longest length allowed.</param>
    /// <returns>
    /// The trimmed text cut to <paramref name="max"/>, or null when there is nothing but white space.
    /// </returns>
    public static string? Clean(string? value, int max)
    {
        return string.IsNullOrWhiteSpace(value) ? null : Truncate(value.Trim(), max);
    }

    /// <summary>Prepares the payer's e-mail address for Stripe.</summary>
    /// <param name="value">The address, or null.</param>
    /// <returns>
    /// The trimmed address when it has an at sign, no white space inside and fits Stripe's limit; otherwise null, so a
    /// malformed address never makes Stripe refuse the session.
    /// </returns>
    public static string? Email(string? value)
    {
        var email = value?.Trim();
        return email is { Length: > 0 and <= MaxEmailLength } && email.Contains('@') && !email.Any(char.IsWhiteSpace) ? email : null;
    }
}
