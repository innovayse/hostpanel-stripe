using Hostpanel.Sdk.Base;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Lifecycle;
using Hostpanel.Sdk.Plugins.Payment;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Configuration;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Stripe payment gateway plugin. A payment is a Stripe Checkout Session: the payer is redirected to Stripe's
/// hosted page, comes back to the host's return address, and the host reads the result with
/// <see cref="GetStatusAsync(string, CancellationToken)"/> (after <see cref="CompleteAsync"/>, which reads the same
/// state). This is the entry point named in <c>plugin.json</c>: it reads the settings, is the one place that composes the
/// Infrastructure client, since the host builds the plugin from its configuration, and hands each call to the use case
/// that holds its rules: <see cref="StripeCheckoutService"/> (create, status, refund, cancel),
/// <see cref="StripeSavedMethodService"/> and <see cref="StripeStoredChargeService"/> (cards and SEPA bank accounts
/// kept at Stripe and charged without the payer present, <see cref="IStoredCredentialPlugin"/>),
/// <see cref="StripeConnectionCheck"/> (the admin's Test connection) and <see cref="StripeWebhookEndpoint"/> (the
/// webhook the host forwards to the callback route declared in <c>plugin.json</c>, <see cref="IPluginEndpoints"/>).
/// Configured from the admin Integrations page via <c>integration:stripe:*</c> settings.
/// </summary>
public sealed class StripePaymentGateway
    : PaymentGatewayBase, IPaymentCancelPlugin, IPaymentReturnPlugin, IPaymentRefundStatePlugin, IStoredCredentialPlugin, IPluginEndpoints, IPluginStatus
{
    /// <summary>The plugin id as declared in plugin.json.</summary>
    public const string PluginId = "stripe";

    /// <summary>The prefixes of a secret or restricted API key; a publishable key (<c>pk_</c>) is refused because it cannot create a session.</summary>
    private static readonly string[] SecretKeyPrefixes = ["sk_", "rk_"];

    /// <summary>Structured logger.</summary>
    private readonly ILogger<StripePaymentGateway> _logger;

    /// <summary>HTTP client used for all Stripe calls.</summary>
    private readonly HttpClient _http;

    /// <summary>The clock a webhook signature timestamp is checked against.</summary>
    private readonly TimeProvider _clock;

    /// <summary>
    /// The transport built for the secret key last used, kept so a call reuses it instead of building a new one. It is
    /// replaced when the saved key changes. Reads and writes of a reference are atomic, so no lock is needed: two calls
    /// that build one at the same moment only waste a small object.
    /// </summary>
    private volatile StripeTransport? _transport;

    /// <summary>Initializes the gateway; called by the plugin activator via ActivatorUtilities.</summary>
    /// <param name="configuration">Composed configuration carrying the integration settings.</param>
    /// <param name="logger">Structured logger.</param>
    /// <param name="httpClientFactory">Factory for the outbound HTTP client.</param>
    public StripePaymentGateway(
        IConfiguration configuration,
        ILogger<StripePaymentGateway> logger,
        IHttpClientFactory httpClientFactory)
        : this(configuration, logger, httpClientFactory.CreateClient(PluginId))
    {
    }

    /// <summary>
    /// Test seam: initializes the gateway with an explicit HTTP client. Internal on purpose: ActivatorUtilities
    /// must only ever see the factory constructor, since an ambient HttpClient is not registered in DI.
    /// </summary>
    /// <param name="configuration">Composed configuration carrying the integration settings.</param>
    /// <param name="logger">Structured logger.</param>
    /// <param name="httpClient">HTTP client used for Stripe calls.</param>
    /// <param name="clock">The clock a webhook signature timestamp is checked against; the system clock when null.</param>
    internal StripePaymentGateway(
        IConfiguration configuration,
        ILogger<StripePaymentGateway> logger,
        HttpClient httpClient,
        TimeProvider? clock = null)
        : base(PluginId, configuration, logger)
    {
        _logger = logger;
        _http = httpClient;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>
    /// Gets the ISO 4217 numeric code of the configured currency, or <c>000</c> when the setting names a currency
    /// this plugin does not offer, so no invoice matches and the host never offers the gateway for it.
    /// </summary>
    public string CurrencyCode => StripeCurrency.TryGetNumeric(ConfiguredAlpha(), out var numeric) ? numeric : StripeCurrency.UnknownNumeric;

    /// <inheritdoc/>
    /// <remarks>
    /// With <c>multi_currency</c> on, any currency the plugin offers is accepted, and each payment is charged in the
    /// currency of its invoice; otherwise only the configured currency is.
    /// </remarks>
    public bool AcceptsCurrency(string currencyNumeric)
    {
        return IsMultiCurrency()
            ? StripeCurrency.FindAlpha(currencyNumeric) is not null
            : string.Equals(currencyNumeric, CurrencyCode, StringComparison.Ordinal);
    }

    /// <inheritdoc/>
    public async Task<PaymentSession> CreatePaymentAsync(PaymentInstruction instruction, CancellationToken ct)
    {
        return await CreateCheckoutService().CreatePaymentAsync(instruction, ct);
    }

    /// <inheritdoc/>
    public async Task<GatewayPaymentStatus> GetStatusAsync(string gatewayOrderId, CancellationToken ct)
    {
        return await CreateCheckoutService().GetStatusAsync(gatewayOrderId, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A Checkout Session holds no value that only the payer's browser has: Stripe settles the payment on its own page and
    /// the return address carries nothing the plugin needs. What the host asks for here is therefore the session read
    /// afresh, right when the payer comes back, so the payment settles on return without waiting for the next poll.
    /// Reading is idempotent, so a payer who returns twice changes nothing. The parameters of the return request come from
    /// the payer's browser and are never read.
    /// </remarks>
    public async Task<GatewayPaymentStatus> CompleteAsync(
        string gatewayOrderId,
        IReadOnlyDictionary<string, string> returnParameters,
        CancellationToken ct)
    {
        return await CreateCheckoutService().GetStatusAsync(gatewayOrderId, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// This overload carries no refund id, so no idempotency key is sent: two partial refunds of the same amount are
    /// both legitimate. The host calls <see cref="RefundAsync(RefundInstruction, CancellationToken)"/> instead.
    /// </remarks>
    public async Task<string> RefundAsync(string gatewayOrderId, long amountMinor, CancellationToken ct)
    {
        return await CreateCheckoutService().RefundAsync(gatewayOrderId, amountMinor, null, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The host's <see cref="RefundInstruction.RefundId"/> becomes Stripe's <c>Idempotency-Key</c>, so a retry of the
    /// same refund after a timeout or a crash answers the first refund instead of refunding again. A host that knows
    /// refunds finish later calls <see cref="StartRefundAsync"/> instead.
    /// </remarks>
    public async Task<string> RefundAsync(RefundInstruction instruction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        var result = await CreateCheckoutService().StartRefundAsync(instruction, ct);
        return result.GatewayReference;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Stripe accepts a refund to a bank account and finishes it later, so the answer is pending until Stripe says
    /// <c>succeeded</c>. The refund id is the idempotency key, as in
    /// <see cref="RefundAsync(RefundInstruction, CancellationToken)"/>. When the host passes the payment intent and the
    /// currency the payment was charged in, the refund is made without reading the session first.
    /// </remarks>
    public async Task<PaymentRefundResult> StartRefundAsync(RefundInstruction instruction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        return await CreateCheckoutService().StartRefundAsync(instruction, ct);
    }

    /// <inheritdoc/>
    public async Task<PaymentRefundResult> GetRefundStateAsync(
        RefundInstruction instruction, string gatewayReference, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        return await CreateCheckoutService().GetRefundStateAsync(gatewayReference, ct);
    }

    /// <inheritdoc/>
    public async Task<PaymentCancelResult> CancelPaymentAsync(string gatewayOrderId, CancellationToken ct)
    {
        return await CreateCheckoutService().CancelPaymentAsync(gatewayOrderId, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Reads the account behind the secret key, which proves the key works. See <see cref="StripeConnectionCheck"/>.
    /// </remarks>
    public async Task<PluginStatusReport> GetStatusAsync(CancellationToken ct)
    {
        IStripeApi client;
        try
        {
            client = CreateClient();
        }
        catch (InvalidOperationException)
        {
            // CreateClient refuses a missing or wrong kind of key with a fixed message that holds no key.
            return StripeConnectionCheck.KeyRefused;
        }

        var webhookConfigured = !string.IsNullOrWhiteSpace(GetConfig(StripeConfigKeys.WebhookSecret));
        return await new StripeConnectionCheck(client, webhookConfigured, _logger).RunAsync(ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Verifies the <c>Stripe-Signature</c> header over the raw body with the saved webhook secret and answers the
    /// plain text acknowledgement Stripe waits for. See <see cref="StripeWebhookEndpoint"/>.
    /// </remarks>
    public async Task<PluginReply> HandleAsync(PluginCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);

        // The secret is read per call, since the admin may change it while the plugin is loaded.
        var endpoint = new StripeWebhookEndpoint(
            GetConfig(StripeConfigKeys.WebhookSecret), new StripeEventReader(), _clock, TryCreateClient(), _logger);
        return await endpoint.HandleAsync(call, ct);
    }

    /// <inheritdoc/>
    public async Task<CredentialCustomerResult> EnsureCustomerAsync(
        CredentialCustomerContext context, CancellationToken ct)
    {
        return await CreateSavedMethodService().EnsureCustomerAsync(context, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The session is a Stripe Checkout page in setup mode, so the mode is <see cref="SaveMethodMode.Redirect"/>: the
    /// payer enters the card on Stripe's page and no front end part of the plugin is needed.
    /// </remarks>
    public async Task<SaveMethodSession> BeginSaveMethodAsync(SaveMethodContext context, CancellationToken ct)
    {
        return await CreateSavedMethodService().BeginSaveMethodAsync(context, ct);
    }

    /// <inheritdoc/>
    public async Task<SavedMethodResult> CompleteSaveMethodAsync(string sessionId, CancellationToken ct)
    {
        return await CreateSavedMethodService().CompleteSaveMethodAsync(sessionId, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Charges the card off session with a PaymentIntent, passing the host's key to Stripe as the
    /// <c>Idempotency-Key</c>. A card the issuer declined is <see cref="StoredChargeOutcome.Declined"/>; one that needs
    /// the payer to authenticate is <see cref="StoredChargeOutcome.ActionRequired"/> with Stripe's page.
    /// </remarks>
    public async Task<StoredChargeResult> ChargeAsync(StoredChargeInstruction instruction, CancellationToken ct)
    {
        return await CreateChargeService().ChargeAsync(instruction, ct);
    }

    /// <inheritdoc/>
    public async Task<StoredChargeLookup> FindChargeAsync(
        string customerRef, string idempotencyKey, CancellationToken ct)
    {
        return await CreateChargeService().FindChargeAsync(customerRef, idempotencyKey, ct);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SavedMethod>> ListMethodsAsync(string customerRef, CancellationToken ct)
    {
        return await CreateSavedMethodService().ListMethodsAsync(customerRef, ct);
    }

    /// <inheritdoc/>
    public async Task SetDefaultMethodAsync(string customerRef, string methodRef, CancellationToken ct)
    {
        await CreateSavedMethodService().SetDefaultMethodAsync(customerRef, methodRef, ct);
    }

    /// <inheritdoc/>
    public async Task RemoveMethodAsync(string customerRef, string methodRef, CancellationToken ct)
    {
        await CreateSavedMethodService().RemoveMethodAsync(customerRef, methodRef, ct);
    }

    /// <summary>Builds the Stripe client of the saved secret key when it is usable.</summary>
    /// <returns>The client, or null when the secret key is missing or of the wrong kind.</returns>
    private IStripeApi? TryCreateClient()
    {
        try
        {
            return CreateClient();
        }
        catch (InvalidOperationException)
        {
            // CreateClient refuses a missing or wrong kind of key with a fixed message that holds no key.
            return null;
        }
    }

    /// <summary>Builds the payment use cases, against the Stripe client of the saved secret key.</summary>
    /// <returns>The service, working in the currency and with the options this instance is set to.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private StripeCheckoutService CreateCheckoutService()
    {
        return new StripeCheckoutService(CreateClient(), ConfiguredAlpha(), IsMultiCurrency(), ReadCheckoutOptions(), _logger);
    }

    /// <summary>Builds the Stripe Checkout, refund and account client from the saved secret key.</summary>
    /// <returns>The Stripe API port, implemented by the Infrastructure client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private IStripeApi CreateClient()
    {
        return new StripeApiClient(GetTransport());
    }

    /// <summary>Builds the Stripe stored credential client from the saved secret key.</summary>
    /// <returns>The stored credential port, implemented by the Infrastructure client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private IStripeStoredApi CreateStoredClient()
    {
        return new StripeStoredClient(GetTransport());
    }

    /// <summary>
    /// Gets the transport every Stripe call goes through, built from the saved secret key. The key is read on every call,
    /// since the admin may change it while the plugin is loaded; the transport is rebuilt only when it did.
    /// </summary>
    /// <returns>The transport, which holds the key and sends it in the <c>Authorization</c> header only.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private StripeTransport GetTransport()
    {
        var key = GetConfig(StripeConfigKeys.SecretKey)?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            throw new InvalidOperationException("Stripe is not configured: secret_key is required.");
        }

        if (!SecretKeyPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)))
        {
            // The key itself is never part of the message.
            throw new InvalidOperationException("Stripe secret_key must be a secret (sk_) or restricted (rk_) key.");
        }

        var current = _transport;
        if (current is not null && current.UsesKey(key))
        {
            return current;
        }

        var created = new StripeTransport(_http, key, _clock);
        _transport = created;
        return created;
    }

    /// <summary>Builds the use cases that keep a client's cards at Stripe.</summary>
    /// <returns>The service, working against the stored credential client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private StripeSavedMethodService CreateSavedMethodService()
    {
        return new StripeSavedMethodService(CreateStoredClient(), ReadCheckoutOptions(), ConfiguredAlpha(), _logger);
    }

    /// <summary>Builds the use cases that charge a saved card.</summary>
    /// <returns>The service, charging in the currency this instance is set to.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private StripeStoredChargeService CreateChargeService()
    {
        return new StripeStoredChargeService(CreateStoredClient(), ConfiguredAlpha(), IsMultiCurrency(), _logger);
    }

    /// <summary>Reads the Checkout settings the administrator may have saved.</summary>
    /// <returns>The options; every blank setting keeps Stripe's own default.</returns>
    private StripeCheckoutOptions ReadCheckoutOptions()
    {
        return StripeCheckoutOptions.FromSettings(
            GetConfig(StripeConfigKeys.AutomaticTax),
            GetConfig(StripeConfigKeys.ThreeDSecure),
            GetConfig(StripeConfigKeys.StatementDescriptorSuffix),
            GetConfig(StripeConfigKeys.PaymentMethodTypes));
    }

    /// <summary>Reads the <c>multi_currency</c> setting.</summary>
    /// <returns><see langword="true"/> only when the administrator turned it on.</returns>
    private bool IsMultiCurrency()
    {
        return bool.TryParse(GetConfig(StripeConfigKeys.MultiCurrency), out var enabled) && enabled;
    }

    /// <summary>Reads the configured currency, defaulting when none is saved.</summary>
    /// <returns>The alpha code, upper case, or the raw saved text when the plugin does not offer it.</returns>
    private string ConfiguredAlpha()
    {
        var saved = GetConfig(StripeConfigKeys.Currency)?.Trim();
        return string.IsNullOrEmpty(saved) ? StripeCurrency.DefaultAlpha : saved.ToUpperInvariant();
    }
}
