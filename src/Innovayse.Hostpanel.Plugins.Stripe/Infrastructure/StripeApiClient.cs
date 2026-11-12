using System.Globalization;
using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;

/// <summary>
/// A thin client for the Stripe Checkout and refund calls the plugin makes. It talks to the API directly instead of
/// through a Stripe library, so the package stays one assembly: the host refuses a package that carries an assembly it
/// already provides, and a library's own dependencies would have to ship beside it. The requests and answers travel
/// through the shared <see cref="StripeTransport"/>.
/// </summary>
internal sealed class StripeApiClient : IStripeApi
{
    /// <summary>Checkout Session mode for a one-off payment.</summary>
    private const string PaymentMode = "payment";

    /// <summary>
    /// The value that makes Stripe keep the card of a payment on its customer for later charges without the payer.
    /// </summary>
    private const string OffSessionUsage = "off_session";

    /// <summary>Quantity of the single line item.</summary>
    private const string SingleQuantity = "1";

    /// <summary>The path of the Checkout Sessions collection.</summary>
    private const string SessionsPath = "/v1/checkout/sessions";

    /// <summary>The path of the refunds collection.</summary>
    private const string RefundsPath = "/v1/refunds";

    /// <summary>The transport every call goes through.</summary>
    private readonly StripeTransport _transport;

    /// <summary>Initializes a new instance of the <see cref="StripeApiClient"/> class.</summary>
    /// <param name="transport">The transport every call goes through.</param>
    public StripeApiClient(StripeTransport transport)
    {
        _transport = transport;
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

        if (instruction.CustomerId is not null)
        {
            // The card is attached to this customer and kept for off session use, so it is the card the stored charge
            // service later charges for the same customer.
            form.Add(new("customer", instruction.CustomerId));
            form.Add(new("payment_intent_data[setup_future_usage]", OffSessionUsage));
        }

        var response = await _transport.SendAsync(HttpMethod.Post, SessionsPath, form, instruction.IdempotencyKey, ct);
        return ReadSession(response);
    }

    /// <inheritdoc/>
    public async Task<StripeCheckoutSession> GetCheckoutSessionAsync(string sessionId, CancellationToken ct)
    {
        RequireSessionId(sessionId);
        var response = await _transport.SendAsync(HttpMethod.Get, $"{SessionsPath}/{sessionId}", null, null, ct);
        return ReadSession(response);
    }

    /// <inheritdoc/>
    public async Task<StripeCheckoutSession> ExpireCheckoutSessionAsync(string sessionId, CancellationToken ct)
    {
        RequireSessionId(sessionId);

        // Expiring twice is refused by Stripe, not repeated, so the caller reads the session first and needs no key.
        var response = await _transport.SendAsync(HttpMethod.Post, $"{SessionsPath}/{sessionId}/expire", [], null, ct);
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
        var response = await _transport.SendAsync(HttpMethod.Post, RefundsPath, form, instruction.IdempotencyKey, ct);
        return StripeJson.String(response, StripeFields.Id) ?? throw StripeApiException.InvalidResponse();
    }

    /// <summary>Refuses a value that is not a Checkout Session id, so it cannot alter the request path.</summary>
    /// <param name="sessionId">The value to check.</param>
    /// <exception cref="ArgumentException"><paramref name="sessionId"/> is not a Checkout Session id.</exception>
    private static void RequireSessionId(string sessionId)
    {
        if (!StripeIds.IsCheckoutSession(sessionId))
        {
            throw new ArgumentException("Not a Stripe Checkout Session id.", nameof(sessionId));
        }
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
            throw StripeApiException.InvalidResponse();
        }
    }
}
