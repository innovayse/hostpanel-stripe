namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The error types and codes the plugin itself reports through <see cref="StripeApiException"/>, beside the ones
/// Stripe sends. They are fixed machine readable words, never text taken from a response.
/// </summary>
internal static class StripeErrorTypes
{
    /// <summary>The call never produced an HTTP answer: a connection failure, a refused certificate, a DNS failure.</summary>
    public const string Transport = "transport_error";

    /// <summary>The call ran out of time before Stripe answered.</summary>
    public const string Timeout = "timeout";

    /// <summary>Stripe answered, but the body was not a JSON object of the expected shape.</summary>
    public const string InvalidResponse = "invalid_response";

    /// <summary>The answer came from another host than the one that was called.</summary>
    public const string RedirectedAway = "redirected_away";

    /// <summary>A lookup ended before it read every object it needed to.</summary>
    public const string LookupIncomplete = "lookup_incomplete";

    /// <summary>An attempt failed with a code the plugin does not know.</summary>
    public const string UnrecognizedRefusal = "unrecognized_refusal";

    /// <summary>Stripe's <c>error.code</c> for an object that does not exist.</summary>
    public const string ResourceMissing = "resource_missing";

    /// <summary>The status reported when there was no HTTP answer at all.</summary>
    public const int NoStatus = 0;

    /// <summary>The HTTP status Stripe answers for an object that does not exist.</summary>
    public const int NotFoundStatus = 404;
}
