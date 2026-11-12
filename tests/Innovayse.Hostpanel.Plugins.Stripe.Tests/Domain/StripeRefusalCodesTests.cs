using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary>
/// <see cref="StripeRefusalCodes"/>: an attempt is a final refusal only for a code Stripe documents as one, a failure
/// that passes is never a refusal, and a code in no table is never read as one.
/// </summary>
public sealed class StripeRefusalCodesTests
{
    /// <summary>The codes that ask the payer to authenticate.</summary>
    /// <param name="code">The error code.</param>
    [Theory]
    [InlineData("authentication_required")]
    [InlineData("authentication_not_handled")]
    public void Classify_AnAuthenticationCode_AsksThePayerToAuthenticate(string code)
    {
        StripeRefusalCodes.Classify(code, null).Should().Be(StripePaymentError.AuthenticationRequired);
    }

    /// <summary>
    /// Every error code whose Stripe description says the payment method was declined, restricted, expired or
    /// incorrect, or failed authentication, is a final refusal.
    /// </summary>
    /// <param name="code">The error code.</param>
    [Theory]
    [InlineData("authentication_failure")]
    [InlineData("card_decline_rate_limit_exceeded")]
    [InlineData("expired_card")]
    [InlineData("expired_payment_method")]
    [InlineData("incorrect_address")]
    [InlineData("incorrect_cvc")]
    [InlineData("incorrect_number")]
    [InlineData("incorrect_postal_code")]
    [InlineData("incorrect_zip")]
    [InlineData("insufficient_funds")]
    [InlineData("invalid_cvc")]
    [InlineData("invalid_expiry_month")]
    [InlineData("invalid_expiry_year")]
    [InlineData("invalid_number")]
    [InlineData("payment_intent_authentication_failure")]
    [InlineData("payment_method_customer_decline")]
    [InlineData("payment_method_provider_decline")]
    [InlineData("payment_method_restricted")]
    public void Classify_ADocumentedFinalCode_IsDeclined(string code)
    {
        StripeRefusalCodes.Classify(code, null).Should().Be(StripePaymentError.Declined);
    }

    /// <summary>The documented failures that pass are retryable, with or without a decline code.</summary>
    /// <param name="code">The error code.</param>
    [Theory]
    [InlineData("processing_error")]
    [InlineData("try_again_later")]
    [InlineData("issuer_not_available")]
    [InlineData("rate_limit")]
    [InlineData("lock_timeout")]
    [InlineData("api_error")]
    [InlineData("payment_method_not_available")]
    public void Classify_ADocumentedPassingCode_IsRetryable(string code)
    {
        StripeRefusalCodes.Classify(code, null).Should().Be(StripePaymentError.Retryable);
        StripeRefusalCodes.Classify(code, "generic_decline").Should().Be(StripePaymentError.Retryable);
    }

    /// <summary>A declined card is decided by its decline code, and is declined when Stripe sends none.</summary>
    /// <param name="declineCode">The decline code, or null.</param>
    /// <param name="expectedName">
    /// The name of the meaning; a name, because the enum is internal and a public test method cannot take it.
    /// </param>
    [Theory]
    [InlineData(null, nameof(StripePaymentError.Declined))]
    [InlineData("generic_decline", nameof(StripePaymentError.Declined))]
    [InlineData("incorrect_address", nameof(StripePaymentError.Declined))]
    [InlineData("insufficient_funds", nameof(StripePaymentError.Declined))]
    [InlineData("lost_card", nameof(StripePaymentError.Declined))]
    [InlineData("authentication_required", nameof(StripePaymentError.AuthenticationRequired))]
    [InlineData("authentication_not_handled", nameof(StripePaymentError.AuthenticationRequired))]
    [InlineData("approve_with_id", nameof(StripePaymentError.Retryable))]
    [InlineData("issuer_not_available", nameof(StripePaymentError.Retryable))]
    [InlineData("processing_error", nameof(StripePaymentError.Retryable))]
    [InlineData("reenter_transaction", nameof(StripePaymentError.Retryable))]
    [InlineData("try_again_later", nameof(StripePaymentError.Retryable))]
    [InlineData("mobile_device_authentication_required", nameof(StripePaymentError.Unrecognized))]
    [InlineData("a_decline_code_added_later", nameof(StripePaymentError.Unrecognized))]
    public void Classify_ACardDeclined_IsDecidedByItsDeclineCode(string? declineCode, string expectedName)
    {
        StripeRefusalCodes.Classify("card_declined", declineCode)
            .Should().Be(Enum.Parse<StripePaymentError>(expectedName));
    }

    /// <summary>
    /// A code in no table, a missing code, a decline code outside a declined card and a documented code that names no
    /// refusal are unrecognized.
    /// </summary>
    /// <param name="code">The error code, or null.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("a_code_added_after_this_was_written")]
    [InlineData("generic_decline")]
    [InlineData("payment_intent_payment_attempt_failed")]
    [InlineData("payment_intent_payment_attempt_expired")]
    [InlineData("payment_method_provider_timeout")]
    public void Classify_AnythingElse_IsUnrecognized(string? code)
    {
        StripeRefusalCodes.Classify(code, "generic_decline").Should().Be(StripePaymentError.Unrecognized);
    }
}
