using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// Checks the <c>Stripe-Signature</c> header of a webhook. The header is <c>t=&lt;unix seconds&gt;,v1=&lt;hex&gt;</c>
/// (one or more <c>v1</c> values); each <c>v1</c> is the HMAC-SHA256, keyed with the webhook secret, of the
/// timestamp, a dot and the exact request body. The check is written out here so the plugin stays one assembly.
/// </summary>
internal static class StripeWebhookSignature
{
    /// <summary>The header part that carries the signed timestamp.</summary>
    private const string TimestampName = "t";

    /// <summary>The header part that carries a signature; Stripe may send several.</summary>
    private const string SignatureName = "v1";

    /// <summary>The longest a signed timestamp may differ from the clock before the request is refused as a possible replay.</summary>
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Verifies a webhook request.</summary>
    /// <param name="body">The raw request body, byte for byte as received; any re-serialisation breaks the signature.</param>
    /// <param name="header">The value of the <c>Stripe-Signature</c> header, or null when it was absent.</param>
    /// <param name="secret">The webhook signing secret (<c>whsec_...</c>).</param>
    /// <param name="now">The current time.</param>
    /// <param name="tolerance">How far the signed timestamp may be from <paramref name="now"/>.</param>
    /// <returns>The verdict; only <see cref="StripeSignatureVerdict.Valid"/> means the body may be trusted.</returns>
    public static StripeSignatureVerdict Verify(
        ReadOnlySpan<byte> body,
        string? header,
        string secret,
        DateTimeOffset now,
        TimeSpan tolerance)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        if (string.IsNullOrWhiteSpace(header))
        {
            return StripeSignatureVerdict.Missing;
        }

        string? timestampText = null;
        var signatures = new List<string>();
        foreach (var part in header.Split(','))
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2)
            {
                continue;
            }

            var name = pair[0].Trim();
            if (name == TimestampName)
            {
                timestampText = pair[1].Trim();
            }
            else if (name == SignatureName)
            {
                signatures.Add(pair[1].Trim());
            }
        }

        // The null test comes first, so the compiler knows the text is set below and no null-forgiving operator is needed.
        if (timestampText is null
            || !long.TryParse(timestampText, NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp)
            || signatures.Count == 0)
        {
            return StripeSignatureVerdict.Malformed;
        }

        var expected = Sign(body, timestampText, secret);
        var matches = false;
        foreach (var signature in signatures)
        {
            // Every candidate is compared, in constant time, so the loop reveals nothing about how much of one matched.
            var candidate = Encoding.ASCII.GetBytes(signature);
            matches |= candidate.Length == expected.Length && CryptographicOperations.FixedTimeEquals(candidate, expected);
        }

        if (!matches)
        {
            return StripeSignatureVerdict.Mismatch;
        }

        var age = now - DateTimeOffset.FromUnixTimeSeconds(timestamp);
        return age.Duration() > tolerance ? StripeSignatureVerdict.Expired : StripeSignatureVerdict.Valid;
    }

    /// <summary>Computes the signature Stripe would send for a body.</summary>
    /// <param name="body">The raw request body.</param>
    /// <param name="timestamp">The timestamp text exactly as written in the header.</param>
    /// <param name="secret">The webhook signing secret.</param>
    /// <returns>The lower-case hex HMAC as ASCII bytes.</returns>
    public static byte[] Sign(ReadOnlySpan<byte> body, string timestamp, string secret)
    {
        var prefix = Encoding.UTF8.GetBytes(timestamp + ".");
        var payload = new byte[prefix.Length + body.Length];
        prefix.CopyTo(payload, 0);
        body.CopyTo(payload.AsSpan(prefix.Length));

        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
        return Encoding.ASCII.GetBytes(Convert.ToHexString(hash).ToLowerInvariant());
    }
}
