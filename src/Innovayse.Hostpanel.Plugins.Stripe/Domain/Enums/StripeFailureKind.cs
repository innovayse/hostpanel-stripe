namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>
/// Why a call to Stripe failed, carried by <see cref="StripeApiException"/> so a caller and a test can tell the cases
/// apart without reading a message. The values start at 1.
/// </summary>
internal enum StripeFailureKind
{
    /// <summary>
    /// The call never produced an HTTP answer: a connection failure, a refused certificate, a broken body.
    /// </summary>
    Transport = 1,

    /// <summary>The call ran out of time before Stripe answered.</summary>
    Timeout = 2,

    /// <summary>
    /// Stripe answered, but the body was too large, not a JSON object, or not the object the call promises.
    /// </summary>
    InvalidResponse = 3,

    /// <summary>The answer came from another host than the one that was called, for example after a redirect.</summary>
    RedirectedAway = 4,

    /// <summary>Stripe answered 429: too many calls were made, so the call can be repeated later.</summary>
    RateLimited = 5,

    /// <summary>Stripe answered with a status of 500 or above, so the call can be repeated later.</summary>
    ServerError = 6,

    /// <summary>Stripe refused the call with another failure status, which repeating it does not change.</summary>
    HttpStatus = 7,

    /// <summary>
    /// A lookup of a charge could not be made complete: the key cannot be put into a search, or the search holds more
    /// matches than it returned. The absence of a charge cannot be trusted.
    /// </summary>
    LookupIncomplete = 8,

    /// <summary>
    /// Stripe reported that an attempt failed with a code the plugin's tables do not hold, so it is unknown whether
    /// the charge was refused or will settle.
    /// </summary>
    UnrecognizedRefusal = 9,
}
