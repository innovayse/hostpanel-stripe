using System.Globalization;
using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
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

    /// <summary>The path of the Checkout Sessions collection.</summary>
    private const string SessionsPath = "/v1/checkout/sessions";

    /// <summary>
    /// The query that makes a session read carry its payment intent, that intent's latest charge and the charge's
    /// dispute, so one call tells whether the payment was taken back. The brackets are percent encoded.
    /// </summary>
    private const string SessionExpand = "?expand%5B%5D=payment_intent.latest_charge.dispute";

    /// <summary>The path of the refunds collection.</summary>
    private const string RefundsPath = "/v1/refunds";

    /// <summary>The path of the account the secret key belongs to.</summary>
    private const string AccountPath = "/v1/account";

    /// <summary>The <c>request_three_d_secure</c> value that asks for authentication on every card that supports it.</summary>
    private const string AnyAuthentication = "any";

    /// <summary>The text Stripe reads as true in a form field.</summary>
    private const string TrueText = "true";

    /// <summary>The <c>tax_behavior</c> value for a price that already contains its tax.</summary>
    private const string InclusiveTax = "inclusive";

    /// <summary>The value that lets Stripe copy what the payer entered onto the customer.</summary>
    private const string AutoUpdate = "auto";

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
            new("metadata[orderNumber]", instruction.OrderNumber),
            new("payment_intent_data[metadata][orderNumber]", instruction.OrderNumber),
            new("payment_intent_data[description]", instruction.ProductName),
            new("locale", instruction.Locale),
        };

        for (var index = 0; index < instruction.Items.Count; index++)
        {
            var item = instruction.Items[index];
            var prefix = $"line_items[{index}]";
            form.Add(new($"{prefix}[quantity]", item.Quantity.ToString(CultureInfo.InvariantCulture)));
            form.Add(new($"{prefix}[price_data][currency]", instruction.Currency.ToLowerInvariant()));
            form.Add(new(
                $"{prefix}[price_data][unit_amount]", item.UnitAmount.ToString(CultureInfo.InvariantCulture)));
            form.Add(new($"{prefix}[price_data][product_data][name]", item.Name));
        }

        if (instruction.CustomerId is not null)
        {
            // The card is attached to this customer and kept for off session use, so it is the card the stored charge
            // service later charges for the same customer.
            form.Add(new("customer", instruction.CustomerId));
            form.Add(new("payment_intent_data[setup_future_usage]", OffSessionUsage));
        }
        else if (instruction.PayerEmail is not null)
        {
            // Stripe refuses an e-mail address beside a customer: the customer already has one.
            form.Add(new("customer_email", instruction.PayerEmail));
        }

        if (instruction.PayerEmail is not null)
        {
            form.Add(new("payment_intent_data[receipt_email]", instruction.PayerEmail));
        }

        AddOptions(form, instruction);
        var response = await _transport.SendAsync(HttpMethod.Post, SessionsPath, form, instruction.IdempotencyKey, ct);
        return ReadSession(response);
    }

    /// <inheritdoc/>
    public async Task<StripeAccount> GetAccountAsync(CancellationToken ct)
    {
        var response = await _transport.SendAsync(HttpMethod.Get, AccountPath, null, null, ct);
        try
        {
            return StripeAccountReader.FromJson(response);
        }
        catch (JsonException)
        {
            throw StripeApiException.InvalidResponse();
        }
    }

    /// <inheritdoc/>
    public async Task<StripeCheckoutSession> GetCheckoutSessionAsync(string sessionId, CancellationToken ct)
    {
        RequireSessionId(sessionId);
        var response = await _transport.SendAsync(HttpMethod.Get, $"{SessionsPath}/{sessionId}{SessionExpand}", null, null, ct);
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
    public async Task<StripeRefund> CreateRefundAsync(StripeRefundInstruction instruction, CancellationToken ct)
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
        return ReadRefund(response);
    }

    /// <inheritdoc/>
    public async Task<StripeRefund> GetRefundAsync(string refundId, CancellationToken ct)
    {
        if (!StripeIds.IsRefund(refundId))
        {
            throw new ArgumentException("Not a Stripe refund id.", nameof(refundId));
        }

        var response = await _transport.SendAsync(HttpMethod.Get, $"{RefundsPath}/{refundId}", null, null, ct);
        return ReadRefund(response);
    }

    /// <inheritdoc/>
    public async Task<string?> FindCheckoutSessionIdAsync(string paymentIntentId, CancellationToken ct)
    {
        if (!StripeIds.IsPaymentIntent(paymentIntentId))
        {
            throw new ArgumentException("Not a Stripe payment intent id.", nameof(paymentIntentId));
        }

        var response = await _transport.SendAsync(
            HttpMethod.Get, $"{SessionsPath}?payment_intent={paymentIntentId}&limit=1", null, null, ct);
        try
        {
            var sessions = StripeJson.Items(response, StripeFields.Data, StripeJson.RequiredId);
            return sessions.Count == 0 ? null : sessions[0];
        }
        catch (JsonException)
        {
            throw StripeApiException.InvalidResponse();
        }
    }

    /// <summary>Adds the administrator's choices to a session form.</summary>
    /// <param name="form">The form being built.</param>
    /// <param name="instruction">What the session is opened for, carrying the options.</param>
    private static void AddOptions(List<KeyValuePair<string, string>> form, StripeCheckoutInstruction instruction)
    {
        var options = instruction.Options;
        for (var index = 0; index < options.PaymentMethodTypes.Count; index++)
        {
            form.Add(new($"payment_method_types[{index}]", options.PaymentMethodTypes[index]));
        }

        if (options.ThreeDSecure == StripeThreeDSecure.Any)
        {
            form.Add(new("payment_method_options[card][request_three_d_secure]", AnyAuthentication));
        }

        if (options.StatementDescriptorSuffix is not null)
        {
            form.Add(new("payment_intent_data[statement_descriptor_suffix]", options.StatementDescriptorSuffix));
        }

        if (!options.AutomaticTax)
        {
            return;
        }

        // Every line is priced tax inclusive, so the total the payer pays stays the host's invoice total and the
        // host's amount check still holds; Stripe only works out how much of it is tax.
        form.Add(new("automatic_tax[enabled]", TrueText));
        for (var index = 0; index < instruction.Items.Count; index++)
        {
            form.Add(new($"line_items[{index}][price_data][tax_behavior]", InclusiveTax));
        }

        form.Add(new("invoice_creation[enabled]", TrueText));
        if (instruction.CustomerId is not null)
        {
            // Stripe Tax needs an address on an existing customer; this lets the payer's own entry fill it in.
            form.Add(new("customer_update[address]", AutoUpdate));
            form.Add(new("customer_update[name]", AutoUpdate));
        }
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

    /// <summary>Reads a refund out of a response, reporting a malformed one as the plugin's own exception.</summary>
    /// <param name="response">The response object.</param>
    /// <returns>The refund.</returns>
    /// <exception cref="StripeApiException">The object is not a refund.</exception>
    private static StripeRefund ReadRefund(JsonElement response)
    {
        try
        {
            return StripeRefundReader.FromJson(response);
        }
        catch (JsonException)
        {
            throw StripeApiException.InvalidResponse();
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
