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

    /// <summary>The documented final refusals are declined.</summary>
    /// <param name="code">The error code.</param>
    [Theory]
    [InlineData("expired_card")]
    [InlineData("incorrect_cvc")]
    [InlineData("incorrect_number")]
    [InlineData("insufficient_funds")]
    [InlineData("invalid_expiry_year")]
    [InlineData("payment_intent_authentication_failure")]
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
    public void Classify_ADocumentedPassingCode_IsRetryable(string code)
    {
        StripeRefusalCodes.Classify(code, null).Should().Be(StripePaymentError.Retryable);
        StripeRefusalCodes.Classify(code, "generic_decline").Should().Be(StripePaymentError.Retryable);
    }

    /// <summary>A declined card is decided by its decline code, and is declined when Stripe sends none.</summary>
    /// <param name="declineCode">The decline code, or null.</param>
    /// <param name="expected">The meaning.</param>
    [Theory]
    [InlineData(null, StripePaymentError.Declined)]
    [InlineData("generic_decline", StripePaymentError.Declined)]
    [InlineData("insufficient_funds", StripePaymentError.Declined)]
    [InlineData("lost_card", StripePaymentError.Declined)]
    [InlineData("approve_with_id", StripePaymentError.Retryable)]
    [InlineData("issuer_not_available", StripePaymentError.Retryable)]
    [InlineData("processing_error", StripePaymentError.Retryable)]
    [InlineData("reenter_transaction", StripePaymentError.Retryable)]
    [InlineData("try_again_later", StripePaymentError.Retryable)]
    [InlineData("a_decline_code_added_later", StripePaymentError.Unrecognized)]
    public void Classify_ACardDeclined_IsDecidedByItsDeclineCode(string? declineCode, StripePaymentError expected)
    {
        StripeRefusalCodes.Classify("card_declined", declineCode).Should().Be(expected);
    }

    /// <summary>
    /// A code in no table, a missing code and a decline code outside a declined card are unrecognized.
    /// </summary>
    /// <param name="code">The error code, or null.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("a_code_added_after_this_was_written")]
    [InlineData("generic_decline")]
    [InlineData("payment_intent_payment_attempt_failed")]
    public void Classify_AnythingElse_IsUnrecognized(string? code)
    {
        StripeRefusalCodes.Classify(code, "generic_decline").Should().Be(StripePaymentError.Unrecognized);
    }
}
