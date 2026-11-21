using System.Globalization;
using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;

/// <summary>
/// A thin client for the Stripe calls behind stored credentials: customers, setup sessions, payment methods and
/// PaymentIntents. The requests and answers travel through the shared <see cref="StripeTransport"/>, so the secret key
/// stays in the <c>Authorization</c> header, and no card number ever passes through the plugin: the payer types the
/// card on Stripe's page, and the plugin only handles the ids and the display members Stripe returns.
/// </summary>
internal sealed class StripeStoredClient : IStripeStoredApi
{
    /// <summary>Checkout Session mode that saves a card without taking a payment.</summary>
    private const string SetupMode = "setup";

    /// <summary>Stripe's <c>true</c> in a form field.</summary>
    private const string TrueText = "true";

    /// <summary>Stripe's <c>error.type</c> for a card that was refused.</summary>
    private const string CardErrorType = "card_error";

    /// <summary>The HTTP status Stripe uses for a refused card.</summary>
    private const int PaymentRequiredStatus = 402;

    /// <summary>The most items asked of Stripe in one list call.</summary>
    private const string PageSize = "100";

    /// <summary>The most objects asked of a search; one client reference or one charge key should find one.</summary>
    private const string SearchSize = "10";

    /// <summary>The path of the customers collection.</summary>
    private const string CustomersPath = "/v1/customers";

    /// <summary>The path of the Checkout Sessions collection.</summary>
    private const string SessionsPath = "/v1/checkout/sessions";

    /// <summary>The path of the payment methods collection.</summary>
    private const string MethodsPath = "/v1/payment_methods";

    /// <summary>The path of the PaymentIntents collection.</summary>
    private const string IntentsPath = "/v1/payment_intents";

    /// <summary>The transport every call goes through.</summary>
    private readonly StripeTransport _transport;

    /// <summary>Initializes a new instance of the <see cref="StripeStoredClient"/> class.</summary>
    /// <param name="transport">The transport every call goes through.</param>
    public StripeStoredClient(StripeTransport transport)
    {
        _transport = transport;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<StripeCustomer>> SearchCustomersAsync(string clientReference, CancellationToken ct)
    {
        Require(StripeIds.IsClientReference(clientReference), nameof(clientReference));

        // The reference has a checked shape, so it needs no escaping inside the quotes of Stripe's query language.
        var query = Uri.EscapeDataString($"metadata['{StripeFields.ClientReferenceMeta}']:'{clientReference}'");
        var path = $"{CustomersPath}/search?query={query}&limit={SearchSize}";
        var response = await _transport.SendAsync(HttpMethod.Get, path, null, null, ct);
        return Read(response, StripeCustomerReader.ListFromJson);
    }

    /// <inheritdoc/>
    public async Task<StripeCustomer> CreateCustomerAsync(StripeCustomerInstruction instruction, CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new($"metadata[{StripeFields.ClientReferenceMeta}]", instruction.ClientReference),
        };
        if (instruction.Email is not null)
        {
            form.Add(new("email", instruction.Email));
        }

        if (instruction.Name is not null)
        {
            form.Add(new("name", instruction.Name));
        }

        var response = await _transport.SendAsync(HttpMethod.Post, CustomersPath, form, instruction.IdempotencyKey, ct);
        return Read(response, StripeCustomerReader.FromJson);
    }

    /// <inheritdoc/>
    public async Task<StripeCustomer> GetCustomerAsync(string customerId, CancellationToken ct)
    {
        Require(StripeIds.IsCustomer(customerId), nameof(customerId));
        var response = await _transport.SendAsync(HttpMethod.Get, $"{CustomersPath}/{customerId}", null, null, ct);
        return Read(response, StripeCustomerReader.FromJson);
    }

    /// <inheritdoc/>
    public async Task<StripeCustomer> SetDefaultMethodAsync(string customerId, string methodId, CancellationToken ct)
    {
        Require(StripeIds.IsCustomer(customerId), nameof(customerId));
        Require(StripeIds.IsPaymentMethod(methodId), nameof(methodId));
        var form = new List<KeyValuePair<string, string>>
        {
            new($"{StripeFields.InvoiceSettings}[{StripeFields.DefaultPaymentMethod}]", methodId),
        };

        var response = await _transport.SendAsync(HttpMethod.Post, $"{CustomersPath}/{customerId}", form, null, ct);
        return Read(response, StripeCustomerReader.FromJson);
    }

    /// <inheritdoc/>
    public async Task<StripeSetupSession> CreateSetupSessionAsync(
        StripeSetupInstruction instruction, CancellationToken ct)
    {
        Require(StripeIds.IsCustomer(instruction.CustomerId), nameof(instruction));

        // A Checkout Session in setup mode creates the SetupIntent itself, and a SetupIntent made that way is for
        // off session use, so the method can be charged later without the payer.
        var form = new List<KeyValuePair<string, string>>
        {
            new("mode", SetupMode),
            new(StripeFields.Customer, instruction.CustomerId),
            new("success_url", instruction.ReturnUrl),
            new("cancel_url", instruction.ReturnUrl),
        };
        for (var index = 0; index < instruction.MethodTypes.Count; index++)
        {
            form.Add(new($"payment_method_types[{index}]", StripeMethodTypes.Word(instruction.MethodTypes[index])));
        }

        if (instruction.Currency is not null)
        {
            // Stripe wants the currency on a setup page that offers a bank debit.
            form.Add(new(StripeFields.Currency, instruction.Currency.ToLowerInvariant()));
        }

        var response = await _transport.SendAsync(HttpMethod.Post, SessionsPath, form, null, ct);
        return Read(response, StripeSetupSessionReader.FromJson);
    }

    /// <inheritdoc/>
    public async Task<StripeSetupSession> GetSetupSessionAsync(string sessionId, CancellationToken ct)
    {
        Require(StripeIds.IsCheckoutSession(sessionId), nameof(sessionId));
        var path = $"{SessionsPath}/{sessionId}?expand[]={StripeFields.SetupIntent}.{StripeFields.PaymentMethod}";
        var response = await _transport.SendAsync(HttpMethod.Get, path, null, null, ct);
        return Read(response, StripeSetupSessionReader.FromJson);
    }

    /// <inheritdoc/>
    public async Task<StripePaymentMethod> GetPaymentMethodAsync(string methodId, CancellationToken ct)
    {
        Require(StripeIds.IsPaymentMethod(methodId), nameof(methodId));
        var response = await _transport.SendAsync(HttpMethod.Get, $"{MethodsPath}/{methodId}", null, null, ct);
        return Read(response, StripePaymentMethodReader.FromJson);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<StripePaymentMethod>> ListPaymentMethodsAsync(
        string customerId, CancellationToken ct)
    {
        Require(StripeIds.IsCustomer(customerId), nameof(customerId));

        // Stripe lists one type per call, so every storable type is asked for and the answers are joined.
        var methods = new List<StripePaymentMethod>();
        foreach (var type in StripeMethodTypes.Storable)
        {
            var path = $"{MethodsPath}?customer={customerId}&type={StripeMethodTypes.Word(type)}&limit={PageSize}";
            var response = await _transport.SendAsync(HttpMethod.Get, path, null, null, ct);
            methods.AddRange(
                Read(response, list => StripeJson.Items(list, StripeFields.Data, StripePaymentMethodReader.FromJson)));
        }

        return methods;
    }

    /// <inheritdoc/>
    public async Task<StripePaymentMethod> DetachPaymentMethodAsync(string methodId, CancellationToken ct)
    {
        Require(StripeIds.IsPaymentMethod(methodId), nameof(methodId));
        var response = await _transport.SendAsync(HttpMethod.Post, $"{MethodsPath}/{methodId}/detach", [], null, ct);
        return Read(response, StripePaymentMethodReader.FromJson);
    }

    /// <inheritdoc/>
    public async Task<StripePaymentIntentPage> ListPaymentIntentsAsync(string customerId, CancellationToken ct)
    {
        Require(StripeIds.IsCustomer(customerId), nameof(customerId));
        var path = $"{IntentsPath}?customer={customerId}&limit={PageSize}";
        var response = await _transport.SendAsync(HttpMethod.Get, path, null, null, ct);
        return Read(response, StripePaymentIntentReader.PageFromJson);
    }

    /// <inheritdoc/>
    public async Task<StripePaymentIntentPage> SearchPaymentIntentsAsync(
        string customerId, string chargeKey, CancellationToken ct)
    {
        Require(StripeIds.IsCustomer(customerId), nameof(customerId));
        Require(StripeIds.IsSearchableChargeKey(chargeKey), nameof(chargeKey));

        // Both values have a checked shape that holds no quote and no backslash, so they need no escaping inside the
        // quotes of Stripe's query language.
        var query = Uri.EscapeDataString(
            $"{StripeFields.Customer}:'{customerId}' AND metadata['{StripeFields.ChargeKeyMeta}']:'{chargeKey}'");
        var path = $"{IntentsPath}/search?query={query}&limit={SearchSize}";
        var response = await _transport.SendAsync(HttpMethod.Get, path, null, null, ct);
        return Read(response, StripePaymentIntentReader.PageFromJson);
    }

    /// <inheritdoc/>
    public async Task<StripePaymentIntent> CreatePaymentIntentAsync(
        StripeIntentInstruction instruction, CancellationToken ct)
    {
        Require(StripeIds.IsCustomer(instruction.CustomerId), nameof(instruction));
        Require(StripeIds.IsPaymentMethod(instruction.MethodId), nameof(instruction));

        // confirm and off_session together make Stripe try the saved card at once, with the payer absent. The host's
        // key is kept in metadata, which is how a charge is found again later: Stripe cannot look an idempotency key
        // up.
        var form = new List<KeyValuePair<string, string>>
        {
            new("amount", instruction.Amount.ToString(CultureInfo.InvariantCulture)),
            new(StripeFields.Currency, instruction.Currency.ToLowerInvariant()),
            new(StripeFields.Customer, instruction.CustomerId),
            new(StripeFields.PaymentMethod, instruction.MethodId),
            new("payment_method_types[0]", StripeMethodTypes.Word(instruction.MethodType)),
            new("confirm", TrueText),
            new("off_session", TrueText),
            new("description", $"Invoice {instruction.InvoiceReference}"),
            new($"metadata[{StripeFields.ChargeKeyMeta}]", instruction.ChargeKey),
            new($"metadata[{StripeFields.InvoiceReferenceMeta}]", instruction.InvoiceReference),
        };

        var reply = await _transport.ExchangeAsync(HttpMethod.Post, IntentsPath, form, instruction.IdempotencyKey, ct);
        return IntentFrom(reply);
    }

    /// <inheritdoc/>
    public async Task<StripePaymentIntent> ConfirmPaymentIntentAsync(
        StripeConfirmInstruction instruction, CancellationToken ct)
    {
        Require(StripeIds.IsPaymentIntent(instruction.IntentId), nameof(instruction));
        Require(StripeIds.IsPaymentMethod(instruction.MethodId), nameof(instruction));
        var form = new List<KeyValuePair<string, string>>
        {
            new(StripeFields.PaymentMethod, instruction.MethodId),
            new("return_url", instruction.ReturnUrl),
        };

        var path = $"{IntentsPath}/{instruction.IntentId}/confirm";
        var reply = await _transport.ExchangeAsync(HttpMethod.Post, path, form, instruction.IdempotencyKey, ct);
        return IntentFrom(reply);
    }

    /// <summary>Refuses an id of the wrong shape, so it cannot alter the request path or query.</summary>
    /// <param name="valid">Whether the id has the right shape.</param>
    /// <param name="parameter">The name of the parameter that held the id.</param>
    /// <exception cref="ArgumentException">The id has the wrong shape.</exception>
    private static void Require(bool valid, string parameter)
    {
        if (!valid)
        {
            throw new ArgumentException("The id has the wrong shape.", parameter);
        }
    }

    /// <summary>Reads an answer with a reader, reporting a malformed one as the plugin's own exception.</summary>
    /// <typeparam name="T">What the reader produces.</typeparam>
    /// <param name="response">The response object.</param>
    /// <param name="reader">Reads the response.</param>
    /// <returns>What the reader produced.</returns>
    /// <exception cref="StripeApiException">The object is not what the call promises.</exception>
    private static T Read<T>(JsonElement response, Func<JsonElement, T> reader)
    {
        try
        {
            return reader(response);
        }
        catch (JsonException)
        {
            // The parser's message can quote the body, so the cause is not carried.
            throw StripeApiException.InvalidResponse();
        }
    }

    /// <summary>
    /// Reads an intent out of an answer. A refused card comes back as 402 with the intent inside the error, and that is
    /// an answer about the charge, not a failure of the call.
    /// </summary>
    /// <param name="reply">What Stripe answered.</param>
    /// <returns>The intent, with the reason when the card was refused.</returns>
    /// <exception cref="StripeApiException">
    /// Stripe refused for a reason other than the card, or the answer is not an intent.
    /// </exception>
    private static StripePaymentIntent IntentFrom(StripeReply reply)
    {
        if (reply.IsSuccess)
        {
            return Read(reply.RequireSuccess(), element => StripePaymentIntentReader.FromJson(element));
        }

        var error = StripeJson.Object(reply.Body, StripeFields.Error);
        var intent = StripeJson.Object(error, StripeFields.PaymentIntent);
        var cardRefused = reply.Status == PaymentRequiredStatus
            && string.Equals(StripeJson.String(error, StripeFields.Type), CardErrorType, StringComparison.Ordinal)
            && intent.ValueKind == JsonValueKind.Object;
        if (!cardRefused)
        {
            throw reply.Failure();
        }

        return Read(intent, element => StripePaymentIntentReader.FromJson(element, error));
    }
}
