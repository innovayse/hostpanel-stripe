using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;

/// <summary>
/// Sends the requests to the Stripe API and reads the answers, for every client of the plugin. The secret key goes in
/// the <c>Authorization</c> header and nowhere else. An answer is read only up to <see cref="MaxResponseBytes"/>, only
/// when it comes from the host that was called, and the whole call must finish within <see cref="RequestTimeout"/> on
/// the clock it is given. Every failure leaves as a <see cref="StripeApiException"/> that carries no inner exception,
/// because the text of a transport or parser failure can repeat what was sent or received.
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

    /// <summary>How many bytes of an answer are read in one step.</summary>
    private const int ReadChunkBytes = 8192;

    /// <summary>The longest one call to Stripe may take before it counts as a timeout.</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The host every answer must come from.</summary>
    private static readonly string ExpectedHost = new Uri(BaseUrl).Host;

    /// <summary>The HTTP client the host's factory handed out.</summary>
    private readonly HttpClient _http;

    /// <summary>The secret API key; sent as a bearer credential and never logged or put in a message.</summary>
    private readonly string _secretKey;

    /// <summary>The clock the timeout of every call runs on, so a test can drive it.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Initializes a new instance of the <see cref="StripeTransport"/> class.</summary>
    /// <param name="http">The HTTP client used for every call.</param>
    /// <param name="secretKey">The secret API key.</param>
    /// <param name="clock">The clock the timeout of every call runs on.</param>
    public StripeTransport(HttpClient http, string secretKey, TimeProvider clock)
    {
        _http = http;
        _secretKey = secretKey;
        _clock = clock;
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
        using var timer = new CancellationTokenSource(RequestTimeout, _clock);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token);
        string body;
        int status;
        try
        {
            // The headers only: with the default the client reads the whole body into memory before it returns, which
            // would make the limit on the body below no limit at all.
            using var response = await _http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            status = (int)response.StatusCode;
            RequireExpectedHost(response, status);
            body = await ReadBoundedAsync(response.Content, status, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Only the timeout fired: the caller did not cancel.
            throw new StripeApiException(
                StripeFailureKind.Timeout, StripeErrorTypes.NoStatus, StripeErrorTypes.Timeout, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            // An IOException is a body that broke after its headers arrived. The cause is dropped on purpose: its text
            // can carry the request address.
            throw new StripeApiException(
                StripeFailureKind.Transport, StripeErrorTypes.NoStatus, StripeErrorTypes.Transport, null);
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
    /// Refuses an answer that did not come from the host that was called. The HTTP client of the host follows redirects
    /// on its own, so a redirect to another host cannot be stopped before the request is repeated there; what this
    /// check guarantees is that such an answer is never read and never believed. An answer that does not report the
    /// address it came from is refused too, since the plugin cannot vouch for it.
    /// </summary>
    /// <param name="response">The answer.</param>
    /// <param name="status">The HTTP status of the answer.</param>
    /// <exception cref="StripeApiException">
    /// The final address of the answer is missing, not https or on another host.
    /// </exception>
    private static void RequireExpectedHost(HttpResponseMessage response, int status)
    {
        var final = response.RequestMessage?.RequestUri;
        if (final is null
            || final.Scheme != Uri.UriSchemeHttps
            || !string.Equals(final.Host, ExpectedHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new StripeApiException(
                StripeFailureKind.RedirectedAway, status, StripeErrorTypes.RedirectedAway, null);
        }
    }

    /// <summary>
    /// Reads at most <see cref="MaxResponseBytes"/> of an answer body as text. The answer arrives with its headers read
    /// only, so the body is still on the wire when this starts: a body that announces more than the limit is refused
    /// without a byte of it being read, and one that does not announce its length is read in steps and abandoned as
    /// soon as it passes the limit.
    /// </summary>
    /// <param name="content">The body.</param>
    /// <param name="status">The HTTP status of the answer, for the exception.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The body text.</returns>
    /// <exception cref="StripeApiException">The body is longer than <see cref="MaxResponseBytes"/>.</exception>
    private static async Task<string> ReadBoundedAsync(HttpContent content, int status, CancellationToken ct)
    {
        if (content.Headers.ContentLength > MaxResponseBytes)
        {
            throw StripeApiException.InvalidResponse(status);
        }

        await using var stream = await content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[ReadChunkBytes];
        int read;
        while ((read = await stream.ReadAsync(chunk.AsMemory(), ct)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes)
            {
                throw StripeApiException.InvalidResponse(status);
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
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
