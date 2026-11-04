namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>One request the stub Stripe API received.</summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="Path">The absolute path and query.</param>
/// <param name="Host">The host the request was addressed to.</param>
/// <param name="Body">The request body as text; empty for a GET.</param>
/// <param name="Authorization">The <c>Authorization</c> header value, or null.</param>
/// <param name="IdempotencyKey">The <c>Idempotency-Key</c> header value, or null when none was sent.</param>
/// <param name="StripeVersion">The <c>Stripe-Version</c> header value, or null.</param>
public sealed record RecordedRequest(
    HttpMethod Method,
    string Path,
    string Host,
    string Body,
    string? Authorization,
    string? IdempotencyKey,
    string? StripeVersion);
