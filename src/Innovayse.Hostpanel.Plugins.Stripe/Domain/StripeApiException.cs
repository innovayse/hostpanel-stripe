using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// A call to Stripe failed: Stripe answered with an error status, answered with something unusable, or did not
/// answer. It carries the kind of failure, the status, and Stripe's machine readable error type and code only, and
/// the codes only when <see cref="StripeErrorCodes.Read"/> accepts them. The message text and the request body are
/// left out because either may echo a credential or a payer detail, and there is never an inner exception for the
/// same reason.
/// </summary>
public sealed class StripeApiException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="StripeApiException"/> class.</summary>
    /// <param name="kind">Why the call failed.</param>
    /// <param name="httpStatus">The HTTP status Stripe answered with; 0 when there was no answer.</param>
    /// <param name="errorType">
    /// Stripe's <c>error.type</c>, for example <c>invalid_request_error</c>; null when the body had none.
    /// </param>
    /// <param name="errorCode">
    /// Stripe's <c>error.code</c>, for example <c>resource_missing</c>; null when the body had none.
    /// </param>
    internal StripeApiException(StripeFailureKind kind, int httpStatus, string? errorType, string? errorCode)
        : base(
            $"Stripe call failed: {kind}, status {httpStatus} "
            + $"(type {errorType ?? "unknown"}, code {errorCode ?? "none"}).")
    {
        Kind = kind;
        HttpStatus = httpStatus;
        ErrorType = errorType;
        ErrorCode = errorCode;
    }

    /// <summary>Gets why the call failed.</summary>
    internal StripeFailureKind Kind { get; }

    /// <summary>Gets the HTTP status Stripe answered with; 0 when there was no answer.</summary>
    public int HttpStatus { get; }

    /// <summary>Gets Stripe's <c>error.type</c>, or null when the body had none or it was not a plain code.</summary>
    public string? ErrorType { get; }

    /// <summary>Gets Stripe's <c>error.code</c>, or null when the body had none or it was not a plain code.</summary>
    public string? ErrorCode { get; }

    /// <summary>Gets a value indicating whether Stripe reported that the requested object does not exist.</summary>
    public bool IsMissingResource => HttpStatus == StripeErrorTypes.NotFoundStatus
        || string.Equals(ErrorCode, StripeErrorTypes.ResourceMissing, StringComparison.Ordinal);

    /// <summary>Creates the failure for an answer that is not the object the call promises.</summary>
    /// <param name="httpStatus">The HTTP status of the answer; 0 when the answer was built by the plugin.</param>
    /// <returns>The failure.</returns>
    internal static StripeApiException InvalidResponse(int httpStatus = StripeErrorTypes.NoStatus)
    {
        return new StripeApiException(
            StripeFailureKind.InvalidResponse, httpStatus, StripeErrorTypes.InvalidResponse, null);
    }

    /// <summary>
    /// Creates the failure for a lookup that could not be made complete, for example because the key cannot be put into
    /// a search, so it cannot say that nothing was found.
    /// </summary>
    /// <returns>The failure.</returns>
    internal static StripeApiException LookupIncomplete()
    {
        return new StripeApiException(
            StripeFailureKind.LookupIncomplete, StripeErrorTypes.NoStatus, StripeErrorTypes.LookupIncomplete, null);
    }

    /// <summary>
    /// Creates the failure for an attempt that failed with a code the plugin does not know, so the charge is neither
    /// refused nor settled as far as the plugin can tell.
    /// </summary>
    /// <param name="errorCode">Stripe's code when it is a plain word; otherwise null.</param>
    /// <returns>The failure.</returns>
    internal static StripeApiException UnrecognizedRefusal(string? errorCode)
    {
        return new StripeApiException(
            StripeFailureKind.UnrecognizedRefusal,
            StripeErrorTypes.NoStatus,
            StripeErrorTypes.UnrecognizedRefusal,
            errorCode);
    }
}
