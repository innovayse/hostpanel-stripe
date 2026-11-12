using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;

/// <summary>What Stripe answered a request: the status and the body, parsed when it was a JSON object.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Body">The body as a JSON element; undefined when the body was not JSON.</param>
internal sealed record StripeReply(int Status, JsonElement Body)
{
    /// <summary>The lowest HTTP status that is a success.</summary>
    private const int FirstSuccess = 200;

    /// <summary>The lowest HTTP status that is no longer a success.</summary>
    private const int FirstNonSuccess = 300;

    /// <summary>The lowest HTTP status that is a server failure.</summary>
    private const int FirstServerError = 500;

    /// <summary>The HTTP status that asks the caller to slow down.</summary>
    private const int TooManyRequests = 429;

    /// <summary>Gets a value indicating whether Stripe answered with a success status.</summary>
    public bool IsSuccess => Status is >= FirstSuccess and < FirstNonSuccess;

    /// <summary>Returns the body of a success answer, or reports the answer as the plugin's own exception.</summary>
    /// <returns>The body, which is a JSON object.</returns>
    /// <exception cref="StripeApiException">
    /// The status is a failure, in which case only the kind, the status and Stripe's error type and code are kept; or
    /// the body of a success is not a JSON object.
    /// </exception>
    public JsonElement RequireSuccess()
    {
        if (!IsSuccess)
        {
            throw Failure();
        }

        return Body.ValueKind == JsonValueKind.Object ? Body : throw StripeApiException.InvalidResponse(Status);
    }

    /// <summary>Builds the exception for a failure status, taking only the error type and code from the body.</summary>
    /// <returns>The exception.</returns>
    public StripeApiException Failure()
    {
        var error = StripeJson.Object(Body, StripeFields.Error);
        return new StripeApiException(
            KindOf(Status),
            Status,
            StripeErrorCodes.Read(StripeJson.String(error, StripeFields.Type)),
            StripeErrorCodes.Read(StripeJson.String(error, StripeFields.Code)));
    }

    /// <summary>
    /// Tells which kind of failure a failure status is, so a caller can tell a call worth repeating later from one that
    /// is refused.
    /// </summary>
    /// <param name="status">The failure status.</param>
    /// <returns>
    /// <see cref="StripeFailureKind.RateLimited"/> for 429, <see cref="StripeFailureKind.ServerError"/> for 500 and
    /// above, else <see cref="StripeFailureKind.HttpStatus"/>.
    /// </returns>
    private static StripeFailureKind KindOf(int status)
    {
        return status switch
        {
            TooManyRequests => StripeFailureKind.RateLimited,
            >= FirstServerError => StripeFailureKind.ServerError,
            _ => StripeFailureKind.HttpStatus,
        };
    }
}
