using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// The payment use cases of the plugin, each against a Stripe Checkout Session: open it, read it, refund its payment and
/// expire it. <see cref="StripePaymentGateway"/> reads the settings and hands them over, so these rules hold no
/// configuration of their own.
/// </summary>
internal sealed class StripeCheckoutService
{
    /// <summary>The longest <c>client_reference_id</c> Stripe accepts.</summary>
    private const int MaxReferenceLength = 200;

    /// <summary>The page locale that lets Stripe detect the payer's language.</summary>
    private const string AutoLocale = "auto";

    /// <summary>The reason logged when the session Stripe returned is not the session the host asked about.</summary>
    private const string SessionIdDiffers = "the session id differs from the requested one";

    /// <summary>The raw status reported for a payment whose dispute was decided against the merchant.</summary>
    private const string DisputeLostRawStatus = "dispute_lost";

    /// <summary>The raw status reported for a session Stripe does not know.</summary>
    private const string MissingRawStatus = "missing";

    /// <summary>The page languages Stripe's hosted page supports among those the host may ask for; any other is left to Stripe's own detection.</summary>
    private static readonly HashSet<string> SupportedLocales = new(StringComparer.OrdinalIgnoreCase)
    {
        "en", "ru", "de", "fr", "es", "it", "pt", "nl", "pl", "cs", "sv", "da", "nb", "fi", "ja", "ko", "zh", "tr", "uk", "ro", "bg", "hu", "el",
    };

    /// <summary>The Stripe calls the use cases make.</summary>
    private readonly IStripeApi _api;

    /// <summary>The upper-case alpha code of the currency this instance is set to.</summary>
    private readonly string _currency;

    /// <summary>Whether a payment may be charged in the currency of its invoice instead of only in <see cref="_currency"/>.</summary>
    private readonly bool _multiCurrency;

    /// <summary>The administrator's choices for every session.</summary>
    private readonly StripeCheckoutOptions _options;

    /// <summary>Structured logger; it never receives a secret or text taken from Stripe's answer.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StripeCheckoutService"/> class.</summary>
    /// <param name="api">The Stripe calls the use cases make.</param>
    /// <param name="currency">The configured currency as an upper-case alpha code, which may be one the plugin does not offer.</param>
    /// <param name="multiCurrency">Whether a payment is charged in the currency of its invoice when that is a currency the plugin offers.</param>
    /// <param name="options">The administrator's choices for every session.</param>
    /// <param name="logger">Structured logger.</param>
    public StripeCheckoutService(IStripeApi api, string currency, bool multiCurrency, StripeCheckoutOptions options, ILogger logger)
    {
        _api = api;
        _currency = currency;
        _multiCurrency = multiCurrency;
        _options = options;
        _logger = logger;
    }

    /// <summary>Opens a Checkout Session for a payment.</summary>
    /// <param name="instruction">Order number, amount in minor units, return URL and optional metadata.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session id and the address of Stripe's hosted page.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The amount is not above zero.</exception>
    /// <exception cref="ArgumentException">The return address is not an absolute https address.</exception>
    /// <exception cref="InvalidOperationException">The configured currency is not one the plugin offers, or Stripe opened a session without a page.</exception>
    /// <exception cref="ArgumentException">The invoice currency is not one this instance charges in.</exception>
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

        var currency = ResolveCurrency(instruction.Currency);
        var amount = StripeAmount.ToStripe(instruction.AmountMinor, currency);
        var orderNumber = StripeText.Truncate(instruction.OrderNumber, MaxReferenceLength);
        var productName = StripeText.Truncate(
            string.IsNullOrWhiteSpace(instruction.Description) ? $"Order {orderNumber}" : instruction.Description.Trim(),
            StripeLineItems.MaxNameLength);
        var items = StripeLineItems.Choose(instruction.Lines, productName, amount, currency);

        // The order number is unique per attempt, so a retried call after a timeout opens no second session; the hash
        // of the amount, currency, return address, e-mail address, lines and options makes a changed request a new key
        // instead of a stale session. The card is saved only on a customer the host got from EnsureCustomerAsync, and
        // only when it asked for it.
        var customerId = instruction.SavePaymentMethod && StripeIds.IsCustomer(instruction.CustomerRef)
            ? instruction.CustomerRef
            : null;
        var payerEmail = StripeText.Email(instruction.PayerEmail);
        var keyExtra = payerEmail + "\n" + _options.Fingerprint();
        var itemsFingerprint = StripeLineItems.Fingerprint(items, productName, amount);
        if (itemsFingerprint.Length > 0)
        {
            keyExtra += "\n" + itemsFingerprint;
        }

        var key = StripeIdempotency.CheckoutKey(
            orderNumber, instruction.AmountMinor, currency, instruction.ReturnUrl, customerId, keyExtra);
        var session = await _api.CreateCheckoutSessionAsync(
            new StripeCheckoutInstruction(
                orderNumber,
                productName,
                instruction.ReturnUrl,
                currency,
                items,
                LocaleFor(instruction.Language),
                customerId,
                payerEmail,
                _options,
                key),
            ct);
        if (string.IsNullOrEmpty(session.Url))
        {
            throw new InvalidOperationException("Stripe opened a session without a payment page address.");
        }

        _logger.LogInformation("Opened Stripe Checkout Session {SessionId} for order {OrderNumber}", session.Id, orderNumber);
        return new PaymentSession(session.Id, session.Url);
    }

    /// <summary>Reads the state of a Checkout Session as the host understands it.</summary>
    /// <param name="gatewayOrderId">The Checkout Session id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The status; a session Stripe does not know is declined.</returns>
    public async Task<GatewayPaymentStatus> GetStatusAsync(string gatewayOrderId, CancellationToken ct)
    {
        StripeCheckoutSession session;
        try
        {
            session = await _api.GetCheckoutSessionAsync(gatewayOrderId, ct);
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

        // A payer whose attempt was refused may try again on the same page, so a session that is still open stays pending
        // and only carries the reason; an expired one is declined.
        var reason = StripeFailureReasons.For(session.Failure);
        return session.Status == StripeCheckoutStatus.Expired
            ? new GatewayPaymentStatus(GatewayPaymentState.Declined, null, raw) { FailureReason = reason }
            : new GatewayPaymentStatus(GatewayPaymentState.Pending, null, raw) { FailureReason = reason };
    }

    /// <summary>Refunds the payment of a paid Checkout Session, for a host that does not send a refund id.</summary>
    /// <param name="gatewayOrderId">The Checkout Session id.</param>
    /// <param name="amountMinor">The amount in ISO minor units.</param>
    /// <param name="idempotencyKey">The key that makes a repeat a no-op at Stripe; null sends none.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The Stripe refund id (<c>re_...</c>); the same one on a repeat under the same key.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amountMinor"/> is not above zero.</exception>
    /// <exception cref="InvalidOperationException">The session holds no captured payment.</exception>
    public async Task<string> RefundAsync(string gatewayOrderId, long amountMinor, string? idempotencyKey, CancellationToken ct)
    {
        var refund = await OpenRefundAsync(gatewayOrderId, amountMinor, null, null, idempotencyKey, ct);
        return refund.Id;
    }

    /// <summary>
    /// Starts a refund and tells where it stands. Stripe accepts a refund that finishes later, for example one to a bank
    /// account, so the answer may be pending.
    /// </summary>
    /// <param name="instruction">The order, the amount, the refund id, and what the host knows of the payment.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The refund as completed or pending, with its Stripe id as the gateway reference.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The amount is not above zero.</exception>
    /// <exception cref="InvalidOperationException">The session holds no captured payment, or Stripe did not take the refund.</exception>
    public async Task<PaymentRefundResult> StartRefundAsync(RefundInstruction instruction, CancellationToken ct)
    {
        var refund = await OpenRefundAsync(
            instruction.GatewayOrderId,
            instruction.AmountMinor,
            instruction.Currency,
            instruction.TransactionId,
            StripeIdempotency.RefundKey(instruction.RefundId),
            ct);
        var result = ToRefundResult(refund);
        if (result.State == PaymentRefundState.Failed)
        {
            // A refund Stripe created and gave up on at once paid nothing, so it is a refusal, as with the other overloads.
            throw new InvalidOperationException("Stripe did not take the refund.");
        }

        return result;
    }

    /// <summary>Reads where a started refund stands, which changes nothing at Stripe.</summary>
    /// <param name="gatewayReference">The Stripe refund id the start answered.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Where the refund stands.</returns>
    /// <exception cref="ArgumentException"><paramref name="gatewayReference"/> is not a Stripe refund id.</exception>
    public async Task<PaymentRefundResult> GetRefundStateAsync(string gatewayReference, CancellationToken ct)
    {
        return ToRefundResult(await _api.GetRefundAsync(gatewayReference, ct));
    }

    /// <summary>
    /// Expires an open Checkout Session. A session that already expired answers
    /// <see cref="PaymentCancelOutcome.AlreadyCancelled"/>; one the payer completed (paid or still settling) or one
    /// Stripe does not know answers <see cref="PaymentCancelOutcome.NotCancellable"/>, since a refund is the way back.
    /// </summary>
    /// <param name="gatewayOrderId">The Checkout Session id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>What came of the cancel.</returns>
    public async Task<PaymentCancelResult> CancelPaymentAsync(string gatewayOrderId, CancellationToken ct)
    {
        StripeCheckoutSession session;
        try
        {
            session = await _api.GetCheckoutSessionAsync(gatewayOrderId, ct);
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
            var expired = await _api.ExpireCheckoutSessionAsync(session.Id, ct);
            _logger.LogInformation("Expired Stripe Checkout Session {SessionId}", expired.Id);
            return new PaymentCancelResult(PaymentCancelOutcome.Cancelled, expired.Id);
        }
        catch (StripeApiException)
        {
            // The expire call can lose a race with the payer finishing, or with a second cancel: read the session again
            // and report what it is now. While it is still open the failure is real and is raised as it was.
            var current = await _api.GetCheckoutSessionAsync(session.Id, ct);
            var result = CancelResultFor(current);
            if (result is null)
            {
                throw;
            }

            return result;
        }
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

    /// <summary>Refunds a payment, reading the session only when the host did not already tell what the plugin needs.</summary>
    /// <param name="gatewayOrderId">The Checkout Session id.</param>
    /// <param name="amountMinor">The amount in the minor units of the currency the payment was charged in.</param>
    /// <param name="currencyNumeric">The ISO 4217 numeric code of that currency when the host sent it; null otherwise.</param>
    /// <param name="transactionId">The payment intent id the plugin reported when the payment was paid, when the host kept it; null otherwise.</param>
    /// <param name="idempotencyKey">The key that makes a repeat a no-op at Stripe; null sends none.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The refund Stripe created.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amountMinor"/> is not above zero.</exception>
    /// <exception cref="InvalidOperationException">The session holds no captured payment.</exception>
    private async Task<StripeRefund> OpenRefundAsync(
        string gatewayOrderId,
        long amountMinor,
        string? currencyNumeric,
        string? transactionId,
        string? idempotencyKey,
        CancellationToken ct)
    {
        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor), "A refund needs an amount above zero.");
        }

        string paymentIntentId;
        string currency;
        string sessionId;
        var knownCurrency = StripeCurrency.FindAlpha(currencyNumeric);
        if (StripeIds.IsPaymentIntent(transactionId) && knownCurrency is not null && StripeIds.IsCheckoutSession(gatewayOrderId))
        {
            // The host kept the payment intent and the currency it was charged in, so no read is needed.
            paymentIntentId = transactionId!;
            currency = knownCurrency;
            sessionId = gatewayOrderId;
        }
        else
        {
            var session = await _api.GetCheckoutSessionAsync(gatewayOrderId, ct);
            if (session.PaymentStatus != StripePaymentStatus.Paid || string.IsNullOrEmpty(session.PaymentIntentId))
            {
                throw new InvalidOperationException("The Stripe session holds no captured payment to refund.");
            }

            // The refund is converted with the currency Stripe charged, not the one configured now, which may have changed since.
            paymentIntentId = session.PaymentIntentId;
            currency = session.Currency ?? RequireCurrency();
            sessionId = session.Id;
        }

        var refund = await _api.CreateRefundAsync(
            new StripeRefundInstruction(paymentIntentId, StripeAmount.ToStripe(amountMinor, currency), sessionId, idempotencyKey),
            ct);
        _logger.LogInformation("Issued Stripe refund {RefundId} for session {SessionId}", refund.Id, sessionId);
        return refund;
    }

    /// <summary>Maps a Stripe refund to the SDK's refund result.</summary>
    /// <param name="refund">The refund as Stripe holds it.</param>
    /// <returns>Completed for a refund that went through, failed for one that failed or was cancelled, pending otherwise.</returns>
    private static PaymentRefundResult ToRefundResult(StripeRefund refund)
    {
        return refund.Status switch
        {
            StripeRefundStatus.Succeeded => PaymentRefundResult.Completed(refund.Id),
            StripeRefundStatus.Failed or StripeRefundStatus.Canceled => PaymentRefundResult.Failed(refund.Id),
            _ => PaymentRefundResult.Pending(refund.Id),
        };
    }

    /// <summary>Picks the currency a payment is charged in.</summary>
    /// <param name="invoiceCurrency">The ISO 4217 numeric code the host sent, or null from a host that sends none.</param>
    /// <returns>The invoice currency when the instance charges in it, otherwise the configured currency for a host that sent none.</returns>
    /// <exception cref="ArgumentException">The currency is not one the plugin offers, or this instance does not charge in it.</exception>
    /// <exception cref="InvalidOperationException">The host sent none and the configured currency is not one the plugin offers.</exception>
    private string ResolveCurrency(string? invoiceCurrency)
    {
        if (invoiceCurrency is null)
        {
            return RequireCurrency();
        }

        var alpha = StripeCurrency.FindAlpha(invoiceCurrency);
        if (alpha is null || (!_multiCurrency && !string.Equals(alpha, _currency, StringComparison.Ordinal)))
        {
            throw new ArgumentException("The currency is not one this Stripe instance charges in.", nameof(invoiceCurrency));
        }

        return alpha;
    }

    /// <summary>Picks the Stripe page locale for a requested language.</summary>
    /// <param name="language">The ISO 639-1 code the host asked for, or null.</param>
    /// <returns>The language when Stripe's hosted page supports it; otherwise <c>auto</c>, which lets Stripe use the payer's browser.</returns>
    private static string LocaleFor(string? language)
    {
        return language is not null && SupportedLocales.Contains(language.Trim()) ? language.Trim().ToLowerInvariant() : AutoLocale;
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

        if (session.DisputeLost)
        {
            // Stripe itself says the payer's bank took the money back and the dispute is closed against the merchant.
            return new GatewayPaymentStatus(GatewayPaymentState.Reversed, null, DisputeLostRawStatus);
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

    /// <summary>Refuses a currency the plugin does not offer.</summary>
    /// <returns>The alpha code, upper case.</returns>
    /// <exception cref="InvalidOperationException">The saved currency is not one the plugin offers.</exception>
    private string RequireCurrency()
    {
        return StripeCurrency.TryGetNumeric(_currency, out _)
            ? _currency
            : throw new InvalidOperationException($"Stripe currency '{_currency}' is not one this plugin offers.");
    }
}
