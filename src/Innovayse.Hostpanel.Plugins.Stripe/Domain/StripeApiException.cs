namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// Stripe answered a request with an error status. It carries the status and Stripe's machine readable error
/// type and code only; the message text and the request body are left out because either may echo a credential
/// or a payer detail.
/// </summary>
public sealed class StripeApiException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="StripeApiException"/> class.</summary>
    /// <param name="httpStatus">The HTTP status Stripe answered with.</param>
    /// <param name="errorType">Stripe's <c>error.type</c>, for example <c>invalid_request_error</c>; null when the body had none.</param>
    /// <param name="errorCode">Stripe's <c>error.code</c>, for example <c>resource_missing</c>; null when the body had none.</param>
    public StripeApiException(int httpStatus, string? errorType, string? errorCode)
        : base($"Stripe answered {httpStatus} (type {errorType ?? "unknown"}, code {errorCode ?? "none"}).")
    {
        HttpStatus = httpStatus;
        ErrorType = errorType;
        ErrorCode = errorCode;
    }

    /// <summary>Gets the HTTP status Stripe answered with.</summary>
    public int HttpStatus { get; }

    /// <summary>Gets Stripe's <c>error.type</c>, or null when the body had none.</summary>
    public string? ErrorType { get; }

    /// <summary>Gets Stripe's <c>error.code</c>, or null when the body had none.</summary>
    public string? ErrorCode { get; }

    /// <summary>Gets a value indicating whether Stripe reported that the requested object does not exist.</summary>
    public bool IsMissingResource => HttpStatus == StripeErrorTypes.NotFoundStatus
        || string.Equals(ErrorCode, StripeErrorTypes.ResourceMissing, StringComparison.Ordinal);
}
