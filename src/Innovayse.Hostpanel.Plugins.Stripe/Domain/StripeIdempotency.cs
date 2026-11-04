using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>Builds the idempotency key of a Checkout Session request.</summary>
internal static class StripeIdempotency
{
    /// <summary>The prefix that tells a Checkout key from any other the account may use.</summary>
    private const string CheckoutPrefix = "checkout-";

    /// <summary>The prefix that tells a refund key from a Checkout key.</summary>
    private const string RefundPrefix = "refund-";

    /// <summary>The separator between the fields that are hashed; no field can contain it, so two different sets never hash alike by concatenation.</summary>
    private const char FieldSeparator = '\n';

    /// <summary>How many hex characters of the digest are kept; 16 is 64 bits, far past any chance of two live orders meeting.</summary>
    private const int DigestLength = 16;

    /// <summary>
    /// Builds the key for opening a session. The same order, amount, currency and return address give the same key, so a
    /// retry after a timeout opens no second session; a changed amount, currency or return address gives a new key, so
    /// Stripe never answers a different request with the first one's session.
    /// </summary>
    /// <param name="orderNumber">The merchant order number, already cut to the length Stripe accepts.</param>
    /// <param name="amountMinor">The amount in ISO minor units.</param>
    /// <param name="currency">The upper-case alpha currency code.</param>
    /// <param name="returnUrl">The return address sent to Stripe.</param>
    /// <returns>The key, at most 226 characters (Stripe allows 255).</returns>
    public static string CheckoutKey(string orderNumber, long amountMinor, string currency, string returnUrl)
    {
        var text = string.Join(
            FieldSeparator,
            amountMinor.ToString(CultureInfo.InvariantCulture),
            currency,
            returnUrl);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        return $"{CheckoutPrefix}{orderNumber}-{digest[..DigestLength]}";
    }

    /// <summary>
    /// Builds the key for a refund from the host's stable refund id. The host reuses the id on every retry of one
    /// refund and gives a different refund a different id, so the same key never stands for two refunds.
    /// </summary>
    /// <param name="refundId">The host's refund id, opaque ASCII of at most 64 characters.</param>
    /// <returns>The key, at most 71 characters (Stripe allows 255).</returns>
    /// <exception cref="ArgumentException"><paramref name="refundId"/> is null, empty or white space.</exception>
    public static string RefundKey(string refundId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refundId);
        return RefundPrefix + refundId;
    }
}
