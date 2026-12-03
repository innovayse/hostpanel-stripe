using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Maps what Stripe says about a failed payment attempt to the SDK's fixed <see cref="PaymentFailureReason"/>, so the
/// host can show the payer a message in their own language and no text from Stripe ever reaches them. A code that is in no
/// table maps to nothing: the plugin names a reason only when Stripe's documentation does.
/// </summary>
internal static class StripeFailureReasons
{
    /// <summary>The error code of a card the issuer declined, whose reason is the decline code.</summary>
    private const string CardDeclined = "card_declined";

    /// <summary>Codes, as an error code or as a decline code, and the reason each one stands for.</summary>
    private static readonly Dictionary<string, PaymentFailureReason> ByCode = new(StringComparer.Ordinal)
    {
        ["insufficient_funds"] = PaymentFailureReason.InsufficientFunds,
        ["expired_card"] = PaymentFailureReason.ExpiredPaymentMethod,
        ["expired_payment_method"] = PaymentFailureReason.ExpiredPaymentMethod,
        ["incorrect_address"] = PaymentFailureReason.InvalidPaymentDetails,
        ["incorrect_cvc"] = PaymentFailureReason.InvalidPaymentDetails,
        ["incorrect_number"] = PaymentFailureReason.InvalidPaymentDetails,
        ["incorrect_pin"] = PaymentFailureReason.InvalidPaymentDetails,
        ["incorrect_postal_code"] = PaymentFailureReason.InvalidPaymentDetails,
        ["incorrect_zip"] = PaymentFailureReason.InvalidPaymentDetails,
        ["invalid_account"] = PaymentFailureReason.InvalidPaymentDetails,
        ["invalid_cvc"] = PaymentFailureReason.InvalidPaymentDetails,
        ["invalid_expiry_month"] = PaymentFailureReason.InvalidPaymentDetails,
        ["invalid_expiry_year"] = PaymentFailureReason.InvalidPaymentDetails,
        ["invalid_number"] = PaymentFailureReason.InvalidPaymentDetails,
        ["invalid_pin"] = PaymentFailureReason.InvalidPaymentDetails,
        ["authentication_required"] = PaymentFailureReason.AuthenticationFailed,
        ["authentication_not_handled"] = PaymentFailureReason.AuthenticationFailed,
        ["authentication_failure"] = PaymentFailureReason.AuthenticationFailed,
        ["payment_intent_authentication_failure"] = PaymentFailureReason.AuthenticationFailed,
        ["fraudulent"] = PaymentFailureReason.FraudSuspected,
        ["lost_card"] = PaymentFailureReason.FraudSuspected,
        ["stolen_card"] = PaymentFailureReason.FraudSuspected,
        ["pickup_card"] = PaymentFailureReason.FraudSuspected,
        ["merchant_blacklist"] = PaymentFailureReason.FraudSuspected,
        ["security_violation"] = PaymentFailureReason.FraudSuspected,
        ["card_velocity_exceeded"] = PaymentFailureReason.LimitExceeded,
        ["card_decline_rate_limit_exceeded"] = PaymentFailureReason.LimitExceeded,
        ["pin_try_exceeded"] = PaymentFailureReason.LimitExceeded,
        ["withdrawal_count_limit_exceeded"] = PaymentFailureReason.LimitExceeded,
        ["card_not_supported"] = PaymentFailureReason.PaymentMethodNotSupported,
        ["currency_not_supported"] = PaymentFailureReason.PaymentMethodNotSupported,
        ["service_not_allowed"] = PaymentFailureReason.PaymentMethodNotSupported,
        ["restricted_card"] = PaymentFailureReason.PaymentMethodBlocked,
        ["payment_method_restricted"] = PaymentFailureReason.PaymentMethodBlocked,
        ["transaction_not_allowed"] = PaymentFailureReason.PaymentMethodBlocked,
        ["not_permitted"] = PaymentFailureReason.PaymentMethodBlocked,
        ["stop_payment_order"] = PaymentFailureReason.PaymentMethodBlocked,
        ["revocation_of_authorization"] = PaymentFailureReason.PaymentMethodBlocked,
        ["revocation_of_all_authorizations"] = PaymentFailureReason.PaymentMethodBlocked,
        ["processing_error"] = PaymentFailureReason.ProcessingError,
        ["try_again_later"] = PaymentFailureReason.ProcessingError,
        ["issuer_not_available"] = PaymentFailureReason.ProcessingError,
        ["reenter_transaction"] = PaymentFailureReason.ProcessingError,
        ["approve_with_id"] = PaymentFailureReason.ProcessingError,
        ["generic_decline"] = PaymentFailureReason.Declined,
        ["do_not_honor"] = PaymentFailureReason.Declined,
        ["do_not_try_again"] = PaymentFailureReason.Declined,
        ["call_issuer"] = PaymentFailureReason.Declined,
        ["no_action_taken"] = PaymentFailureReason.Declined,
        ["payment_method_customer_decline"] = PaymentFailureReason.Declined,
        ["payment_method_provider_decline"] = PaymentFailureReason.Declined,
    };

    /// <summary>Tells why an attempt failed.</summary>
    /// <param name="failure">The error of the attempt, or null when it had none.</param>
    /// <returns>
    /// The reason; for <c>card_declined</c> the one the decline code gives, and a plain decline when there is none or it is
    /// not in the table. Null when there is no error or its code is in no table.
    /// </returns>
    public static PaymentFailureReason? For(StripeAttemptFailure? failure)
    {
        if (failure?.Code is null)
        {
            return null;
        }

        if (string.Equals(failure.Code, CardDeclined, StringComparison.Ordinal))
        {
            return failure.DeclineCode is not null && ByCode.TryGetValue(failure.DeclineCode, out var declined)
                ? declined
                : PaymentFailureReason.Declined;
        }

        return ByCode.TryGetValue(failure.Code, out var reason) ? reason : null;
    }
}
