using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Http;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;

/// <summary>
/// Sends the requests to the Stripe API and reads the answers, for every client of the plugin. The secret key goes in
/// the <c>Authorization</c> header and nowhere else. An answer is read only up to <see cref="MaxResponseBytes"/>, only
/// when it comes from the host that was called, and the sending and the reading of the body must each finish within
/// <see cref="RequestTimeout"/> on the clock it is given. The bounded read, the deadline and the check of the host are
/// the SDK's <see cref="PluginHttp"/>; the transport only maps its faults. Every failure leaves as a
/// <see cref="StripeApiException"/> that carries no inner exception, because the text of a transport or parser failure
/// can repeat what was sent or received.
/// </summary>
internal sealed class StripeTransport
{
    /// <summary>The root of the Stripe API.</summary>
    public const string BaseUrl = "https://api.stripe.com";

    /// <summary>
    /// The API version every call is pinned to, so a Stripe-side default change never alters the response shapes read
    /// here.
    /// </summary>
    public const string ApiVersion = "2024-06-20";

    /// <summary>
    /// The most bytes of an answer the transport reads; the answers it expects are a few kilobytes at most.
    /// </summary>
    public const int MaxResponseBytes = 1024 * 1024;

    /// <summary>The request header that makes a repeated POST a no-op at Stripe.</summary>
    private const string IdempotencyHeader = "Idempotency-Key";

    /// <summary>The request header that pins the API version.</summary>
    private const string VersionHeader = "Stripe-Version";

    /// <summary>The authentication scheme of the secret key.</summary>
    private const string BearerScheme = "Bearer";

    /// <summary>The longest one call to Stripe may take before it counts as a timeout.</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The address every answer must come from.</summary>
    private static readonly Uri ExpectedAddress = new(BaseUrl);

    /// <summary>The HTTP client the host's factory handed out.</summary>
    private readonly HttpClient _http;

    /// <summary>The secret API key; sent as a bearer credential and never logged or put in a message.</summary>
    private readonly string _secretKey;

    /// <summary>The SDK helper that bounds every call, on the clock a test can drive.</summary>
    private readonly PluginHttp _pluginHttp;

    /// <summary>Initializes a new instance of the <see cref="StripeTransport"/> class.</summary>
    /// <param name="http">The HTTP client used for every call.</param>
    /// <param name="secretKey">The secret API key.</param>
    /// <param name="clock">The clock the timeout of every call runs on.</param>
    public StripeTransport(HttpClient http, string secretKey, TimeProvider clock)
    {
        _http = http;
        _secretKey = secretKey;
        _pluginHttp = new PluginHttp(clock);
    }

    /// <summary>Tells whether this transport was built for a secret key.</summary>
    /// <param name="secretKey">The key the caller holds now.</param>
    /// <returns><see langword="true"/> when the transport sends exactly that key, so it can be reused.</returns>
    public bool UsesKey(string secretKey)
    {
        return string.Equals(_secretKey, secretKey, StringComparison.Ordinal);
    }

    /// <summary>Sends a request and returns the body of a success answer.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path below the API root, starting with <c>/v1/</c>, query included.</param>
    /// <param name="form">
    /// The form fields of a POST, with Stripe's nested names written out in full; null for none.
    /// </param>
    /// <param name="idempotencyKey">Makes a repeated call a no-op at Stripe; null sends none.</param>
    /// <param name="ct">Cancellation token of the caller.</param>
    /// <returns>The response object, detached from its document.</returns>
    /// <exception cref="StripeApiException">
    /// Stripe answered with a failure status, or the call got no usable answer.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the call.</exception>
    public async Task<JsonElement> SendAsync(
        HttpMethod method,
        string path,
        IReadOnlyList<KeyValuePair<string, string>>? form,
        string? idempotencyKey,
        CancellationToken ct)
    {
        var reply = await ExchangeAsync(method, path, form, idempotencyKey, ct);
        return reply.RequireSuccess();
    }

    /// <summary>Sends a request and returns what Stripe answered, whatever the status.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path below the API root, starting with <c>/v1/</c>, query included.</param>
    /// <param name="form">
    /// The form fields of a POST, with Stripe's nested names written out in full; null for none.
    /// </param>
    /// <param name="idempotencyKey">Makes a repeated call a no-op at Stripe; null sends none.</param>
    /// <param name="ct">
    /// Cancellation token of the caller; a cancellation the caller asked for stays a cancellation.
    /// </param>
    /// <returns>The status and the body, so a caller can read a refusal that carries an object.</returns>
    /// <exception cref="StripeApiException">
    /// The call got no usable answer: a transport failure, a timeout, an answer from another host or an answer that is
    /// too large. The host then has one exception type to catch.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the call.</exception>
    public async Task<StripeReply> ExchangeAsync(
        HttpMethod method,
        string path,
        IReadOnlyList<KeyValuePair<string, string>>? form,
        string? idempotencyKey,
        CancellationToken ct)
    {
        using var request = CreateRequest(method, path, form, idempotencyKey);
        string body;
        var status = StripeErrorTypes.NoStatus;
        try
        {
            using var response = await _pluginHttp.SendAsync(_http, request, RequestTimeout, ct);
            status = (int)response.StatusCode;
            PluginHttp.EnsureFinalHost(response, ExpectedAddress);
            var bytes = await _pluginHttp.ReadBoundedAsync(response, MaxResponseBytes, RequestTimeout, ct);
            body = Encoding.UTF8.GetString(bytes);
        }
        catch (PluginHttpException ex)
        {
            // The cause is dropped on purpose: the SDK gives a fixed message, and the plugin adds nothing to it.
            throw ToStripeFailure(ex, status);
        }

        return new StripeReply(status, ParseBody(body));
    }

    /// <summary>
    /// Builds a request carrying the credential, the pinned API version and the optional key and form.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path below the API root.</param>
    /// <param name="form">The form fields; null for none.</param>
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c>; null sends none.</param>
    /// <returns>The request.</returns>
    private HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        IReadOnlyList<KeyValuePair<string, string>>? form,
        string? idempotencyKey)
    {
        var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, _secretKey);
        request.Headers.Add(VersionHeader, ApiVersion);
        if (idempotencyKey is not null)
        {
            request.Headers.Add(IdempotencyHeader, idempotencyKey);
        }

        if (form is not null)
        {
            request.Content = new FormUrlEncodedContent(form);
        }

        return request;
    }

    /// <summary>
    /// Maps a fault of the SDK helper to the plugin's own exception, the one place the two vocabularies meet. The
    /// status of the answer is kept when there was one.
    /// </summary>
    /// <param name="fault">The exception the SDK helper raised.</param>
    /// <param name="status">
    /// The HTTP status of the answer, or <see cref="StripeErrorTypes.NoStatus"/> when none came.
    /// </param>
    /// <returns>The exception to throw; it carries no inner exception.</returns>
    private static StripeApiException ToStripeFailure(PluginHttpException fault, int status)
    {
        return fault.Fault switch
        {
            PluginHttpFault.TimedOut => new StripeApiException(
                StripeFailureKind.Timeout, status, StripeErrorTypes.Timeout, null),
            PluginHttpFault.TooLarge => StripeApiException.InvalidResponse(status),
            PluginHttpFault.UnexpectedHost => new StripeApiException(
                StripeFailureKind.RedirectedAway, status, StripeErrorTypes.RedirectedAway, null),
            _ => new StripeApiException(
                StripeFailureKind.Transport, status, StripeErrorTypes.Transport, null),
        };
    }

    /// <summary>Parses a body into a JSON element.</summary>
    /// <param name="body">The body text.</param>
    /// <returns>The element, detached from its document; undefined when the body is not JSON.</returns>
    private static JsonElement ParseBody(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Not JSON: an error page from a proxy, say. The status alone is what is reported.
            return default;
        }
    }
}
