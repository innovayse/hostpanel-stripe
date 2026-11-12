namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>Checks the addresses the plugin sends to Stripe and the addresses it hands to the payer.</summary>
internal static class StripeUrls
{
    /// <summary>The longest address accepted; Stripe's own pages are far shorter.</summary>
    private const int MaxLength = 2048;

    /// <summary>Tells whether a value is an absolute https address of a sensible length.</summary>
    /// <param name="value">The address to check, or null.</param>
    /// <returns>
    /// <see langword="true"/> when it is an absolute address on the https scheme with a host and at most 2048
    /// characters. An address in clear is refused: the payer is sent to it, or back from it, carrying the order.
    /// </returns>
    public static bool IsHttps(string? value)
    {
        return value is { Length: > 0 and <= MaxLength }
            && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps;
    }
}
