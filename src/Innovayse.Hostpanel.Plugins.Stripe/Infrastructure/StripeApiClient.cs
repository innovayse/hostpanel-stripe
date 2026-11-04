using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;

/// <summary>
/// A thin client for the few Stripe REST calls the plugin makes. It talks to the API directly instead of through a
/// Stripe library, so the package stays one assembly: the host refuses a package that carries an assembly it
/// already provides, and a library's own dependencies would have to ship beside it.
/// </summary>
internal sealed partial class StripeApiClient : IStripeApi
{
    /// <summary>The root of the Stripe API.</summary>
    public const string BaseUrl = "https://api.stripe.com";

    /// <summary>The API version every call is pinned to, so a Stripe-side default change never alters the response shapes read here.</summary>
    public const string ApiVersion = "2024-06-20";

    /// <summary>The request header that makes a repeated POST a no-op at Stripe.</summary>
    private const string IdempotencyHeader = "Idempotency-Key";

    /// <summary>The request header that pins the API version.</summary>
    private const string VersionHeader = "Stripe-Version";

    /// <summary>The authentication scheme of the secret key.</summary>
    private const string BearerScheme = "Bearer";

    /// <summary>Checkout Session mode for a one-off payment.</summary>
    private const string PaymentMode = "payment";

    /// <summary>Quantity of the single line item.</summary>
    private const string SingleQuantity = "1";

    /// <summary>The path of the Checkout Sessions collection.</summary>
    private const string SessionsPath = "/v1/checkout/sessions";

    /// <summary>The path of the refunds collection.</summary>
    private const string RefundsPath = "/v1/refunds";

    /// <summary>The HTTP client the host's factory handed out.</summary>
    private readonly HttpClient _http;

    /// <summary>The secret API key; sent as a bearer credential and never logged.</summary>
    private readonly string _secretKey;

    /// <summary>Initializes a new instance of the <see cref="StripeApiClient"/> class.</summary>
    /// <param name="http">The HTTP client used for every call.</param>
    /// <param name="secretKey">The secret API key.</param>
    public StripeApiClient(HttpClient http, string secretKey)
    {
        _http = http;
        _secretKey = secretKey;
    }

    /// <inheritdoc/>
    public async Task<StripeCheckoutSession> CreateCheckoutSessionAsync(StripeCheckoutInstruction instruction, CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("mode", PaymentMode),
            new("success_url", instruction.ReturnUrl),
            new("cancel_url", instruction.ReturnUrl),
            new("client_reference_id", instruction.OrderNumber),
            new("line_items[0][quantity]", SingleQuantity),
            new("line_items[0][price_data][currency]", instruction.Currency.ToLowerInvariant()),
            new("line_items[0][price_data][unit_amount]", instruction.Amount.ToString(CultureInfo.InvariantCulture)),
            new("line_items[0][price_data][product_data][name]", instruction.ProductName),
            new("metadata[orderNumber]", instruction.OrderNumber),
            new("payment_intent_data[metadata][orderNumber]", instruction.OrderNumber),
            new("locale", instruction.Locale),
        };

        var response = await PostAsync(SessionsPath, form, instruction.IdempotencyKey, ct);
        return ReadSession(response);
    }

    /// <inheritdoc/>
    public async Task<StripeCheckoutSession> GetCheckoutSessionAsync(string sessionId, CancellationToken ct)
    {
        if (!SessionIdPattern().IsMatch(sessionId ?? string.Empty))
        {
            throw new ArgumentException("Not a Stripe Checkout Session id.", nameof(sessionId));
        }

        var response = await GetAsync($"{SessionsPath}/{sessionId}", ct);
        return ReadSession(response);
    }

    /// <inheritdoc/>
    public async Task<StripeCheckoutSession> ExpireCheckoutSessionAsync(string sessionId, CancellationToken ct)
    {
        if (!SessionIdPattern().IsMatch(sessionId ?? string.Empty))
        {
            throw new ArgumentException("Not a Stripe Checkout Session id.", nameof(sessionId));
        }

        // Expiring twice is refused by Stripe, not repeated, so the caller reads the session first and needs no key.
        var response = await PostAsync($"{SessionsPath}/{sessionId}/expire", [], null, ct);
        return ReadSession(response);
    }

    /// <inheritdoc/>
    public async Task<string> CreateRefundAsync(StripeRefundInstruction instruction, CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("payment_intent", instruction.PaymentIntentId),
            new("amount", instruction.Amount.ToString(CultureInfo.InvariantCulture)),
            new("metadata[sessionId]", instruction.SessionId),
        };

        // The key comes from the host's refund id: a retry of one refund repeats it and gets the first answer, while two
        // partial refunds of the same amount are different refunds with different ids, so neither blocks the other.
        var response = await PostAsync(RefundsPath, form, instruction.IdempotencyKey, ct);
        return StripeJson.String(response, StripeFields.Id)
            ?? throw new StripeApiException(StripeErrorTypes.NoStatus, StripeErrorTypes.InvalidResponse, null);
    }

    /// <summary>Matches a Checkout Session id: <c>cs_</c> and then letters, digits and underscores only.</summary>
    /// <returns>The compiled expression.</returns>
    [GeneratedRegex("^cs_[A-Za-z0-9_]{1,200}$", RegexOptions.CultureInvariant)]
    private static partial Regex SessionIdPattern();

    /// <summary>Sends a form encoded POST.</summary>
    /// <param name="path">The path below the API root, starting with <c>/v1/</c>.</param>
    /// <param name="form">The form fields; Stripe's nested names such as <c>metadata[orderNumber]</c> are written out in full.</param>
    /// <param name="idempotencyKey">Makes a repeated call a no-op at Stripe; null sends none.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The response object.</returns>
    /// <exception cref="StripeApiException">Stripe answered with an error status.</exception>
    private async Task<JsonElement> PostAsync(
        string path,
        IEnumerable<KeyValuePair<string, string>> form,
        string? idempotencyKey,
        CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Post, path);
        request.Content = new FormUrlEncodedContent(form);
        if (idempotencyKey is not null)
        {
            request.Headers.Add(IdempotencyHeader, idempotencyKey);
        }

        return await SendAsync(request, ct);
    }

    /// <summary>Sends a GET.</summary>
    /// <param name="path">The path below the API root, starting with <c>/v1/</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The response object.</returns>
    /// <exception cref="StripeApiException">Stripe answered with an error status.</exception>
    private async Task<JsonElement> GetAsync(string path, CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Get, path);
        return await SendAsync(request, ct);
    }

    /// <summary>Builds a request carrying the credential and the pinned API version.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path below the API root.</param>
    /// <returns>The request, without a body.</returns>
    private HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, _secretKey);
        request.Headers.Add(VersionHeader, ApiVersion);
        return request;
    }

    /// <summary>Reads a session out of a response, reporting a malformed one as the plugin's own exception.</summary>
    /// <param name="response">The response object.</param>
    /// <returns>The session.</returns>
    /// <exception cref="StripeApiException">The object is not a session.</exception>
    private static StripeCheckoutSession ReadSession(JsonElement response)
    {
        try
        {
            return StripeCheckoutSessionReader.FromJson(response);
        }
        catch (JsonException)
        {
            throw new StripeApiException(StripeErrorTypes.NoStatus, StripeErrorTypes.InvalidResponse, null);
        }
    }

    /// <summary>Sends a request and reads the JSON answer.</summary>
    /// <param name="request">The request.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The response object, detached from its document.</returns>
    /// <exception cref="StripeApiException">
    /// Stripe answered with an error status or a body that is not a JSON object, or the call never got an answer
    /// (a transport failure or a timeout). The host then has one exception type to catch.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the call.</exception>
    private async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string body;
        int status;
        bool succeeded;
        try
        {
            using var response = await _http.SendAsync(request, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            status = (int)response.StatusCode;
            succeeded = response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The HttpClient timeout, not the caller: reported as the plugin's own failure.
            throw new StripeApiException(StripeErrorTypes.NoStatus, StripeErrorTypes.Timeout, null);
        }
        catch (HttpRequestException)
        {
            // The inner exception is dropped on purpose: its text can carry the request address.
            throw new StripeApiException(StripeErrorTypes.NoStatus, StripeErrorTypes.Transport, null);
        }

        JsonElement root = default;
        try
        {
            using var document = JsonDocument.Parse(body);
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Not JSON: an error page from a proxy, say. The status alone is what is reported.
        }

        if (!succeeded)
        {
            var error = StripeJson.Object(root, StripeFields.Error);
            throw new StripeApiException(status, StripeJson.String(error, StripeFields.Type), StripeJson.String(error, StripeFields.Code));
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new StripeApiException(status, StripeErrorTypes.InvalidResponse, null);
        }

        return root;
    }
}
