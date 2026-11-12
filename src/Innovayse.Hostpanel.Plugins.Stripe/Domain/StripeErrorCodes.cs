namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// Keeps a code Stripe sends only when it is a plain machine word, so text taken from an answer can never reach an
/// exception message or a log line.
/// </summary>
internal static class StripeErrorCodes
{
    /// <summary>The longest code kept; Stripe's own codes are well below it.</summary>
    private const int MaxLength = 64;

    /// <summary>Reads an error type, error code or decline code.</summary>
    /// <param name="value">The text from Stripe's answer, or null.</param>
    /// <returns>
    /// The text when it is 1 to 64 characters of lower case letters, digits and underscores; otherwise null.
    /// </returns>
    public static string? Read(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxLength)
        {
            return null;
        }

        foreach (var c in value)
        {
            if (c is not (>= 'a' and <= 'z') and not (>= '0' and <= '9') and not '_')
            {
                return null;
            }
        }

        return value;
    }
}
