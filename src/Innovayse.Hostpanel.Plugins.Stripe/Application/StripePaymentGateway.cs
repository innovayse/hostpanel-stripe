using Hostpanel.Sdk.Base;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Payment;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Configuration;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Stripe payment gateway plugin. A payment is a Stripe Checkout Session: the payer is redirected to Stripe's
/// hosted page, comes back to the host's return address, and the host reads the result with
/// <see cref="GetStatusAsync"/>. This is the entry point named in <c>plugin.json</c>: it holds the payment use cases
/// (create, status, refund, cancel) against <see cref="IStripeApi"/> and is the one place that composes the
/// Infrastructure client, since the host builds the plugin from its configuration. It also keeps cards at Stripe and
/// charges them without the payer present (<see cref="IStoredCredentialPlugin"/>), through
/// <see cref="IStripeStoredApi"/> and the two services that hold those use cases. It also answers the Stripe webhook
/// the host forwards to the callback route declared in <c>plugin.json</c> (<see cref="IPluginEndpoints"/>).
/// Configured from the admin Integrations page via <c>integration:stripe:*</c> settings.
/// </summary>
public sealed class StripePaymentGateway
    : PaymentGatewayBase, IPaymentCancelPlugin, IStoredCredentialPlugin, IPluginEndpoints
{
    /// <summary>The plugin id as declared in plugin.json.</summary>
    public const string PluginId = "stripe";

    /// <summary>The longest product name Stripe accepts on a line item.</summary>
    private const int MaxProductNameLength = 250;

    /// <summary>The longest <c>client_reference_id</c> Stripe accepts.</summary>
    private const int MaxReferenceLength = 200;

    /// <summary>The page locale that lets Stripe detect the payer's language.</summary>
    private const string AutoLocale = "auto";

    /// <summary>The reason logged when the session Stripe returned is not the session the host asked about.</summary>
    private const string SessionIdDiffers = "the session id differs from the requested one";

    /// <summary>The raw status reported for a session Stripe does not know.</summary>
    private const string MissingRawStatus = "missing";

    /// <summary>The prefixes of a secret or restricted API key; a publishable key (<c>pk_</c>) is refused because it cannot create a session.</summary>
    private static readonly string[] SecretKeyPrefixes = ["sk_", "rk_"];

    /// <summary>The page languages Stripe's hosted page supports among those the host may ask for; any other is left to Stripe's own detection.</summary>
    private static readonly HashSet<string> SupportedLocales = new(StringComparer.OrdinalIgnoreCase)
    {
        "en", "ru", "de", "fr", "es", "it", "pt", "nl", "pl", "cs", "sv", "da", "nb", "fi", "ja", "ko", "zh", "tr", "uk", "ro", "bg", "hu", "el",
    };

    /// <summary>Structured logger.</summary>
    private readonly ILogger<StripePaymentGateway> _logger;

    /// <summary>HTTP client used for all Stripe calls.</summary>
    private readonly HttpClient _http;

    /// <summary>The clock a webhook signature timestamp is checked against.</summary>
    private readonly TimeProvider _clock;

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
    public async Task<PaymentSession> CreatePaymentAsync(PaymentInstruction instruction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        if (instruction.AmountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(instruction), "A payment needs an amount above zero.");
        }

        // https only: the payer is sent back to this address carrying the order, so it must not travel in clear.
        if (!Uri.TryCreate(instruction.ReturnUrl, UriKind.Absolute, out var returnUri)
            || returnUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("The return URL must be an absolute https address.", nameof(instruction));
        }

        var client = CreateClient();
        var currency = RequireCurrency();
        var amount = StripeAmount.ToStripe(instruction.AmountMinor, currency);
        var orderNumber = StripeText.Truncate(instruction.OrderNumber, MaxReferenceLength);
        var productName = StripeText.Truncate(
            string.IsNullOrWhiteSpace(instruction.Description) ? $"Order {orderNumber}" : instruction.Description.Trim(),
            MaxProductNameLength);

        // The order number is unique per attempt, so a retried call after a timeout opens no second session; the hash
        // of the amount, currency and return address makes a changed request a new key instead of a stale session.
        // The card is saved only on a customer the host got from EnsureCustomerAsync, and only when it asked for it.
        var customerId = instruction.SavePaymentMethod && StripeIds.IsCustomer(instruction.CustomerRef)
            ? instruction.CustomerRef
            : null;
        var key = StripeIdempotency.CheckoutKey(
            orderNumber, instruction.AmountMinor, currency, instruction.ReturnUrl, customerId);
        var session = await client.CreateCheckoutSessionAsync(
            new StripeCheckoutInstruction(
                orderNumber,
                productName,
                instruction.ReturnUrl,
                currency,
                amount,
                LocaleFor(instruction.Language),
                customerId,
                key),
            ct);
        if (string.IsNullOrEmpty(session.Url))
        {
            throw new InvalidOperationException("Stripe opened a session without a payment page address.");
        }

        _logger.LogInformation("Opened Stripe Checkout Session {SessionId} for order {OrderNumber}", session.Id, orderNumber);
        return new PaymentSession(session.Id, session.Url);
    }

    /// <inheritdoc/>
    public async Task<GatewayPaymentStatus> GetStatusAsync(string gatewayOrderId, CancellationToken ct)
    {
        var client = CreateClient();
        StripeCheckoutSession session;
        try
        {
            session = await client.GetCheckoutSessionAsync(gatewayOrderId, ct);
        }
        catch (StripeApiException ex) when (ex.IsMissingResource)
        {
            // A session Stripe does not know can never be paid: settle it as declined instead of raising.
            _logger.LogWarning("Stripe does not know Checkout Session {SessionId}", gatewayOrderId);
            return new GatewayPaymentStatus(GatewayPaymentState.Declined, null, MissingRawStatus);
        }

        var raw = $"{session.Status}/{session.PaymentStatus}".ToLowerInvariant();
        if (session.PaymentStatus == StripePaymentStatus.Paid)
        {
            return MapPaidStatus(session, raw, gatewayOrderId);
        }

        return session.Status == StripeCheckoutStatus.Expired
            ? new GatewayPaymentStatus(GatewayPaymentState.Declined, null, raw)
            : new GatewayPaymentStatus(GatewayPaymentState.Pending, null, raw);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// This overload carries no refund id, so no idempotency key is sent: two partial refunds of the same amount are
    /// both legitimate. The host calls <see cref="RefundAsync(RefundInstruction, CancellationToken)"/> instead.
    /// </remarks>
    public async Task<string> RefundAsync(string gatewayOrderId, long amountMinor, CancellationToken ct)
    {
        return await RefundCoreAsync(gatewayOrderId, amountMinor, null, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The host's <see cref="RefundInstruction.RefundId"/> becomes Stripe's <c>Idempotency-Key</c>, so a retry of the
    /// same refund after a timeout or a crash answers the first refund instead of refunding again.
    /// </remarks>
    public async Task<string> RefundAsync(RefundInstruction instruction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        return await RefundCoreAsync(
            instruction.GatewayOrderId, instruction.AmountMinor, StripeIdempotency.RefundKey(instruction.RefundId), ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Only an open Checkout Session is expired. A session that already expired answers
    /// <see cref="PaymentCancelOutcome.AlreadyCancelled"/>; one the payer completed (paid or still settling) or one
    /// Stripe does not know answers <see cref="PaymentCancelOutcome.NotCancellable"/>, since a refund is the way back.
    /// </remarks>
    public async Task<PaymentCancelResult> CancelPaymentAsync(string gatewayOrderId, CancellationToken ct)
    {
        var client = CreateClient();
        StripeCheckoutSession session;
        try
        {
            session = await client.GetCheckoutSessionAsync(gatewayOrderId, ct);
        }
        catch (StripeApiException ex) when (ex.IsMissingResource)
        {
            // A session Stripe does not know can never be paid, and there is nothing to expire.
            _logger.LogWarning("Stripe does not know Checkout Session {SessionId}", gatewayOrderId);
            return new PaymentCancelResult(PaymentCancelOutcome.NotCancellable, null);
        }

        var settled = CancelResultFor(session);
        if (settled is not null)
        {
            return settled;
        }

        try
        {
            var expired = await client.ExpireCheckoutSessionAsync(session.Id, ct);
            _logger.LogInformation("Expired Stripe Checkout Session {SessionId}", expired.Id);
            return new PaymentCancelResult(PaymentCancelOutcome.Cancelled, expired.Id);
        }
        catch (StripeApiException)
        {
            // The expire call can lose a race with the payer finishing, or with a second cancel: read the session again
            // and report what it is now. While it is still open the failure is real and is raised as it was.
            var current = await client.GetCheckoutSessionAsync(session.Id, ct);
            var result = CancelResultFor(current);
            if (result is null)
            {
                throw;
            }

            return result;
        }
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
            GetConfig(StripeConfigKeys.WebhookSecret), new StripeEventReader(), _clock, _logger);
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

    /// <summary>Refunds the payment of a paid Checkout Session.</summary>
    /// <param name="gatewayOrderId">The Checkout Session id.</param>
    /// <param name="amountMinor">The amount in ISO minor units.</param>
    /// <param name="idempotencyKey">The key that makes a repeat a no-op at Stripe; null sends none.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The Stripe refund id (<c>re_...</c>); the same one on a repeat under the same key.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amountMinor"/> is not above zero.</exception>
    /// <exception cref="InvalidOperationException">The session holds no captured payment.</exception>
    private async Task<string> RefundCoreAsync(string gatewayOrderId, long amountMinor, string? idempotencyKey, CancellationToken ct)
    {
        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor), "A refund needs an amount above zero.");
        }

        var client = CreateClient();
        var session = await client.GetCheckoutSessionAsync(gatewayOrderId, ct);
        if (session.PaymentStatus != StripePaymentStatus.Paid || string.IsNullOrEmpty(session.PaymentIntentId))
        {
            throw new InvalidOperationException("The Stripe session holds no captured payment to refund.");
        }

        // The refund is converted with the currency Stripe charged, not the one configured now, which may have changed since.
        var currency = session.Currency ?? RequireCurrency();
        var refundId = await client.CreateRefundAsync(
            new StripeRefundInstruction(
                session.PaymentIntentId, StripeAmount.ToStripe(amountMinor, currency), session.Id, idempotencyKey),
            ct);
        _logger.LogInformation("Issued Stripe refund {RefundId} for session {SessionId}", refundId, session.Id);
        return refundId;
    }

    /// <summary>
    /// Maps a session Stripe says is paid, but only when Stripe states everything the host checks the payment against: the
    /// session is the one asked about, the currency is one this plugin offers and the amount is positive. The host skips its
    /// amount and currency check for a value that is missing, so a gap here would settle an invoice for any sum. Anything
    /// less is pending with a warning, which credits nothing and keeps the payment open for an operator.
    /// </summary>
    /// <param name="session">The session as Stripe holds it, with a paid payment status.</param>
    /// <param name="raw">The raw status text to report.</param>
    /// <param name="requestedSessionId">The session id the host asked about.</param>
    /// <returns>The paid status, or a pending one when something the host must check is missing.</returns>
    private GatewayPaymentStatus MapPaidStatus(StripeCheckoutSession session, string raw, string requestedSessionId)
    {
        if (!string.Equals(session.Id, requestedSessionId, StringComparison.Ordinal))
        {
            return Hold(raw, requestedSessionId, SessionIdDiffers);
        }

        if (!StripeReceivedMoney.TryRead(session.Currency, session.AmountTotal, out var money, out var rejection))
        {
            return Hold(raw, requestedSessionId, rejection);
        }

        return new GatewayPaymentStatus(
            GatewayPaymentState.Paid,
            session.PaymentIntentId ?? session.Id,
            raw,
            money.AmountMinor,
            money.CurrencyNumeric);
    }

    /// <summary>Answers pending for a session that is paid on Stripe but cannot be reported as paid, and logs why.</summary>
    /// <param name="raw">The raw status text to report.</param>
    /// <param name="requestedSessionId">The session id the host asked about.</param>
    /// <param name="reason">The fixed reason, never text taken from Stripe's answer.</param>
    /// <returns>The pending status.</returns>
    private GatewayPaymentStatus Hold(string raw, string requestedSessionId, string reason)
    {
        _logger.LogWarning("Stripe Checkout Session {SessionId} is paid but is held as pending: {Reason}", requestedSessionId, reason);
        return new GatewayPaymentStatus(GatewayPaymentState.Pending, null, raw);
    }

    /// <summary>Tells what a session that cannot be expired now amounts to as a cancel result.</summary>
    /// <param name="session">The session as Stripe holds it.</param>
    /// <returns>
    /// <see cref="PaymentCancelOutcome.AlreadyCancelled"/> for an expired session, <see cref="PaymentCancelOutcome.NotCancellable"/>
    /// for a completed one, or null while the session is still open and can be expired.
    /// </returns>
    private static PaymentCancelResult? CancelResultFor(StripeCheckoutSession session)
    {
        if (session.Status == StripeCheckoutStatus.Expired)
        {
            return new PaymentCancelResult(PaymentCancelOutcome.AlreadyCancelled, session.Id);
        }

        return session.Status == StripeCheckoutStatus.Complete || session.PaymentStatus == StripePaymentStatus.Paid
            ? new PaymentCancelResult(PaymentCancelOutcome.NotCancellable, session.Id)
            : null;
    }

    /// <summary>Builds the Stripe Checkout and refund client from the saved secret key.</summary>
    /// <returns>The Stripe API port, implemented by the Infrastructure client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private IStripeApi CreateClient()
    {
        return new StripeApiClient(CreateTransport());
    }

    /// <summary>Builds the Stripe stored credential client from the saved secret key.</summary>
    /// <returns>The stored credential port, implemented by the Infrastructure client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private IStripeStoredApi CreateStoredClient()
    {
        return new StripeStoredClient(CreateTransport());
    }

    /// <summary>Builds the transport every Stripe call goes through from the saved secret key.</summary>
    /// <returns>The transport, which holds the key and sends it in the <c>Authorization</c> header only.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private StripeTransport CreateTransport()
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

        return new StripeTransport(_http, key, _clock);
    }

    /// <summary>Builds the use cases that keep a client's cards at Stripe.</summary>
    /// <returns>The service, working against the stored credential client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private StripeSavedMethodService CreateSavedMethodService()
    {
        return new StripeSavedMethodService(CreateStoredClient(), _logger);
    }

    /// <summary>Builds the use cases that charge a saved card.</summary>
    /// <returns>The service, charging in the currency this instance is set to.</returns>
    /// <exception cref="InvalidOperationException">
    /// The secret key is not set, or is not a secret or restricted key.
    /// </exception>
    private StripeStoredChargeService CreateChargeService()
    {
        return new StripeStoredChargeService(CreateStoredClient(), ConfiguredAlpha(), _logger);
    }

    /// <summary>Reads the configured currency, defaulting when none is saved.</summary>
    /// <returns>The alpha code, upper case, or the raw saved text when the plugin does not offer it.</returns>
    private string ConfiguredAlpha()
    {
        var saved = GetConfig(StripeConfigKeys.Currency)?.Trim();
        return string.IsNullOrEmpty(saved) ? StripeCurrency.DefaultAlpha : saved.ToUpperInvariant();
    }

    /// <summary>Reads the configured currency and refuses one the plugin does not offer.</summary>
    /// <returns>The alpha code, upper case.</returns>
    /// <exception cref="InvalidOperationException">The saved currency is not one the plugin offers.</exception>
    private string RequireCurrency()
    {
        var alpha = ConfiguredAlpha();
        return StripeCurrency.TryGetNumeric(alpha, out _)
            ? alpha
            : throw new InvalidOperationException($"Stripe currency '{alpha}' is not one this plugin offers.");
    }

    /// <summary>Picks the Stripe page locale for a requested language.</summary>
    /// <param name="language">The ISO 639-1 code the host asked for, or null.</param>
    /// <returns>The language when Stripe's hosted page supports it; otherwise <c>auto</c>, which lets Stripe use the payer's browser.</returns>
    private static string LocaleFor(string? language)
    {
        return language is not null && SupportedLocales.Contains(language.Trim()) ? language.Trim().ToLowerInvariant() : AutoLocale;
    }
}
