using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The documented error codes and decline codes of a payment attempt that did not go through, as explicit tables. An
/// attempt is a final refusal only when Stripe's own documentation says so for the code it sent; a code that is in no
/// table, or none at all, is <see cref="StripePaymentError.Unrecognized"/>, never a decline.
/// </summary>
internal static class StripeRefusalCodes
{
    /// <summary>The error code that carries a decline code with the issuer's reason.</summary>
    private const string CardDeclined = "card_declined";

    /// <summary>Error codes that mean the payer must authenticate.</summary>
    private static readonly HashSet<string> Authentication = new(StringComparer.Ordinal)
    {
        "authentication_required",
        "authentication_not_handled",
    };

    /// <summary>Error codes Stripe documents as failures that pass, so the same charge may succeed later.</summary>
    private static readonly HashSet<string> RetryableCodes = new(StringComparer.Ordinal)
    {
        "processing_error",
        "try_again_later",
        "issuer_not_available",
        "rate_limit",
        "lock_timeout",
        "api_error",
    };

    /// <summary>Error codes Stripe documents as final refusals of a card or of the payer's authentication.</summary>
    private static readonly HashSet<string> FinalCodes = new(StringComparer.Ordinal)
    {
        "expired_card",
        "incorrect_cvc",
        "incorrect_number",
        "incorrect_zip",
        "insufficient_funds",
        "invalid_cvc",
        "invalid_expiry_month",
        "invalid_expiry_year",
        "invalid_number",
        "card_decline_rate_limit_exceeded",
        "payment_intent_authentication_failure",
    };

    /// <summary>Decline codes Stripe documents as reasons that pass, so the same charge may succeed later.</summary>
    private static readonly HashSet<string> RetryableDeclineCodes = new(StringComparer.Ordinal)
    {
        "approve_with_id",
        "issuer_not_available",
        "processing_error",
        "reenter_transaction",
        "try_again_later",
    };

    /// <summary>Decline codes Stripe documents as final reasons for a declined card.</summary>
    private static readonly HashSet<string> FinalDeclineCodes = new(StringComparer.Ordinal)
    {
        "call_issuer",
        "card_not_supported",
        "card_velocity_exceeded",
        "currency_not_supported",
        "do_not_honor",
        "do_not_try_again",
        "duplicate_transaction",
        "expired_card",
        "fraudulent",
        "generic_decline",
        "incorrect_cvc",
        "incorrect_number",
        "incorrect_pin",
        "incorrect_zip",
        "insufficient_funds",
        "invalid_account",
        "invalid_amount",
        "invalid_cvc",
        "invalid_expiry_month",
        "invalid_expiry_year",
        "invalid_number",
        "invalid_pin",
        "lost_card",
        "merchant_blacklist",
        "new_account_information_available",
        "no_action_taken",
        "not_permitted",
        "offline_pin_required",
        "online_or_offline_pin_required",
        "pickup_card",
        "pin_try_exceeded",
        "restricted_card",
        "revocation_of_all_authorizations",
        "revocation_of_authorization",
        "security_violation",
        "service_not_allowed",
        "stolen_card",
        "stop_payment_order",
        "testmode_decline",
        "transaction_not_allowed",
        "withdrawal_count_limit_exceeded",
    };

    /// <summary>Tells what an error that Stripe reported for an attempt means.</summary>
    /// <param name="code">Stripe's <c>error.code</c> when it is a plain word; otherwise null.</param>
    /// <param name="declineCode">Stripe's <c>decline_code</c> when it is a plain word; otherwise null.</param>
    /// <returns>
    /// Authentication required, retryable or declined when a table holds the code; <c>card_declined</c> is decided by
    /// its decline code when there is one, and is declined without one. Anything else is unrecognized.
    /// </returns>
    public static StripePaymentError Classify(string? code, string? declineCode)
    {
        if (code is null)
        {
            return StripePaymentError.Unrecognized;
        }

        if (Authentication.Contains(code))
        {
            return StripePaymentError.AuthenticationRequired;
        }

        if (RetryableCodes.Contains(code))
        {
            return StripePaymentError.Retryable;
        }

        if (string.Equals(code, CardDeclined, StringComparison.Ordinal))
        {
            return ClassifyDecline(declineCode);
        }

        return FinalCodes.Contains(code) ? StripePaymentError.Declined : StripePaymentError.Unrecognized;
    }

    /// <summary>Tells what the decline code of a <c>card_declined</c> error means.</summary>
    /// <param name="declineCode">Stripe's <c>decline_code</c>, or null when it sent none.</param>
    /// <returns>Declined for no code or a final one, retryable for a passing one, otherwise unrecognized.</returns>
    private static StripePaymentError ClassifyDecline(string? declineCode)
    {
        if (declineCode is null || FinalDeclineCodes.Contains(declineCode))
        {
            return StripePaymentError.Declined;
        }

        return RetryableDeclineCodes.Contains(declineCode)
            ? StripePaymentError.Retryable
            : StripePaymentError.Unrecognized;
    }
}
