using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>Builds the idempotency keys of the Stripe requests that must not be repeated.</summary>
internal static class StripeIdempotency
{
    /// <summary>The prefix that tells a Checkout key from any other the account may use.</summary>
    private const string CheckoutPrefix = "checkout-";

    /// <summary>The prefix that tells a refund key from a Checkout key.</summary>
    private const string RefundPrefix = "refund-";

    /// <summary>The prefix that tells a customer key from any other key the account may use.</summary>
    private const string CustomerPrefix = "customer-";

    /// <summary>The prefix that tells a stored charge key from any other key the account may use.</summary>
    private const string StoredChargePrefix = "storedcharge-";

    /// <summary>The prefix that tells the key of an authentication step from the key of the charge before it.</summary>
    private const string AuthenticationPrefix = "authenticate-";

    /// <summary>
    /// The separator between the fields that are hashed; no field can contain it, so two different sets never hash
    /// alike by concatenation.
    /// </summary>
    private const char FieldSeparator = '\n';

    /// <summary>
    /// How many hex characters of the digest are kept; 16 is 64 bits, far past any chance of two live orders meeting.
    /// </summary>
    private const int DigestLength = 16;

    /// <summary>
    /// Builds the key for opening a session. The same order, amount, currency and return address give the same key, so a
    /// retry after a timeout opens no second session; a changed amount, currency, return address or customer gives a new
    /// key, so Stripe never answers a different request with the first one's session, and a card is never saved on the
    /// customer of an earlier attempt.
    /// </summary>
    /// <param name="orderNumber">The merchant order number, already cut to the length Stripe accepts.</param>
    /// <param name="amountMinor">The amount in ISO minor units.</param>
    /// <param name="currency">The upper-case alpha currency code.</param>
    /// <param name="returnUrl">The return address sent to Stripe.</param>
    /// <param name="customerId">The customer the card is saved on, or null for a payment that saves none.</param>
    /// <param name="extra">
    /// Any other value that changes what is sent to Stripe (the payer's e-mail address, the options), so a changed one
    /// is a new key: Stripe refuses a key reused with other parameters. Null or empty adds nothing.
    /// </param>
    /// <returns>The key, at most 226 characters (Stripe allows 255).</returns>
    public static string CheckoutKey(
        string orderNumber, long amountMinor, string currency, string returnUrl, string? customerId, string? extra = null)
    {
        var text = string.Join(
            FieldSeparator,
            amountMinor.ToString(CultureInfo.InvariantCulture),
            currency,
            returnUrl,
            customerId ?? string.Empty,
            extra ?? string.Empty);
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

    /// <summary>
    /// Builds the key for creating a customer. The same client reference with the same contact details gives the same
    /// key, so a retry opens no second customer while Stripe still remembers the key; changed contact details give a
    /// new key, because Stripe refuses one key with different parameters.
    /// </summary>
    /// <param name="clientReference">The host's client reference, at most 128 characters.</param>
    /// <param name="email">The e-mail address sent to Stripe, or null.</param>
    /// <param name="name">The display name sent to Stripe, or null.</param>
    /// <returns>The key, at most 154 characters (Stripe allows 255).</returns>
    public static string CustomerKey(string clientReference, string? email, string? name)
    {
        var text = string.Join(FieldSeparator, email ?? string.Empty, name ?? string.Empty);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        return $"{CustomerPrefix}{clientReference}-{digest[..DigestLength]}";
    }

    /// <summary>
    /// Builds the key for charging a saved card from the host's idempotency key. The host reuses its key on every retry
    /// of one attempt and gives a new attempt a new key, so the same Stripe key never stands for two charges.
    /// </summary>
    /// <param name="hostKey">The host's idempotency key, opaque ASCII of at most 64 characters.</param>
    /// <returns>The key, at most 77 characters (Stripe allows 255).</returns>
    /// <exception cref="ArgumentException"><paramref name="hostKey"/> is null, empty or white space.</exception>
    public static string StoredChargeKey(string hostKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostKey);
        return StoredChargePrefix + hostKey;
    }

    /// <summary>
    /// Builds the key for the step that asks the payer to authenticate a charge, from the host's idempotency key. It
    /// differs from the key of the charge itself, because Stripe keeps one answer per key and the two calls differ.
    /// </summary>
    /// <param name="hostKey">The host's idempotency key, opaque ASCII of at most 64 characters.</param>
    /// <returns>The key, at most 77 characters (Stripe allows 255).</returns>
    /// <exception cref="ArgumentException"><paramref name="hostKey"/> is null, empty or white space.</exception>
    public static string AuthenticationKey(string hostKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostKey);
        return AuthenticationPrefix + hostKey;
    }
}
