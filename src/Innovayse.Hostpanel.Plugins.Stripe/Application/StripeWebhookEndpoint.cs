using System.Text;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Receives the Stripe webhook the host forwards to the plugin's callback route: it checks the signature over the raw
/// body, drops an event it has already seen and answers the plain acknowledgement Stripe waits for. Stripe retries
/// any answer that is not 2xx, so an event the plugin does not act on is still answered 200, and only a request that
/// fails verification (or reaches a plugin with no signing secret) is answered 400.
/// </summary>
/// <remarks>
/// A callback never settles a payment. A payment settles through
/// <see cref="StripePaymentGateway.GetStatusAsync(string, CancellationToken)"/>, which always reads Stripe's own state.
/// What a verified Checkout Session event does is hint: when the session was paid, failed or expired, the endpoint asks
/// the host to read that order now (<see cref="IPluginHostPaymentApi.RequestOrderReadAsync"/>), so a delayed method
/// such as SEPA Direct Debit settles when Stripe says so instead of at the next poll. The host may ignore the request,
/// and a host without that interface is simply not asked. The hint is idempotent, so it is sent before the redelivery
/// check: a retry after a failed first attempt still delivers it. The verified event is also logged and recorded once
/// in the plugin store, for a limited time, which makes a redelivery a visible no-op. A dispute that was decided and a
/// refund that failed or changed carry no session, so the session of their payment intent is looked up and read the same
/// way: the host reads the status itself and reverses a payment whose dispute was lost, or learns that a refund finished or
/// failed. Disputes, failed refunds and failed payments are also logged as warnings.
/// </remarks>
internal sealed class StripeWebhookEndpoint
{
    /// <summary>The callback path declared in <c>plugin.json</c> under <c>api.callbacks</c>; the host serves it at <c>/api/plugins/stripe/callback/webhook</c>.</summary>
    public const string Route = "/webhook";

    /// <summary>The request header that carries Stripe's signature.</summary>
    private const string SignatureHeader = "Stripe-Signature";

    /// <summary>The media type of every answer: Stripe reads only the status.</summary>
    private const string TextPlain = "text/plain; charset=utf-8";

    /// <summary>The acknowledgement body of an accepted delivery.</summary>
    private const string Acknowledged = "OK";

    /// <summary>The body of a delivery that failed verification; it names nothing about why, so it teaches a forger nothing.</summary>
    private const string Refused = "Invalid signature";

    /// <summary>The body answered when the plugin has no signing secret and so can verify nothing.</summary>
    private const string NotConfigured = "Webhook is not configured";

    /// <summary>The prefix of the store key under which a seen event is recorded.</summary>
    private const string EventKeyPrefix = "stripe:event:";

    /// <summary>How long a seen event is remembered: past Stripe's three day retry window, and inside the store's limit.</summary>
    private static readonly TimeSpan EventRetention = TimeSpan.FromDays(7);

    /// <summary>The webhook signing secret, or null when none is saved.</summary>
    private readonly string? _secret;

    /// <summary>Reads the payload of an event whose signature is valid.</summary>
    private readonly IStripeEventReader _reader;

    /// <summary>The clock the signature timestamp is compared with.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Finds the session of a payment intent, or null when the secret key is not usable.</summary>
    private readonly IStripeApi? _api;

    /// <summary>Structured logger; it never receives a header or a body.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StripeWebhookEndpoint"/> class.</summary>
    /// <param name="secret">The webhook signing secret (<c>whsec_...</c>), or null or white space when none is saved.</param>
    /// <param name="reader">Reads the payload of a verified event.</param>
    /// <param name="clock">The clock the signature timestamp is checked against.</param>
    /// <param name="api">The Stripe calls that find the session of a payment intent; null when the secret key is not usable, so such an event is only logged.</param>
    /// <param name="logger">Structured logger.</param>
    public StripeWebhookEndpoint(string? secret, IStripeEventReader reader, TimeProvider clock, IStripeApi? api, ILogger logger)
    {
        _api = api;
        _secret = string.IsNullOrWhiteSpace(secret) ? null : secret.Trim();
        _reader = reader;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Answers one delivery.</summary>
    /// <param name="call">The callback call the host forwarded: raw body, headers and the plugin store.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A raw reply: 200 for an accepted or repeated delivery, 400 for a refused one.</returns>
    public async Task<PluginReply> HandleAsync(PluginCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);

        if (call.Area != PluginArea.Callback || call.Method != PluginRouteMethod.Post || call.Route != Route)
        {
            // The host only forwards declared callback routes; this guards a call made some other way.
            return PluginReply.Problem(404, "route_not_found");
        }

        if (_secret is null)
        {
            _logger.LogWarning("A Stripe webhook arrived but webhook_secret is not set, so it cannot be verified");
            return Text(400, NotConfigured);
        }

        var handler = new StripeWebhookHandler(_secret, _reader, _clock);
        var outcome = handler.Handle(call.Body.Span, FindHeader(call, SignatureHeader));
        if (outcome.Verdict != StripeSignatureVerdict.Valid)
        {
            _logger.LogWarning("A Stripe webhook was refused: signature {Verdict}", outcome.Verdict);
            return Text(400, Refused);
        }

        // An event the plugin does not act on, or one without an id, is acknowledged and dropped: a non 2xx answer
        // would only make Stripe send it again.
        if (outcome.Kind == StripeEventKind.Ignored || string.IsNullOrEmpty(outcome.EventId))
        {
            return Text(200, Acknowledged);
        }

        var sessionId = await FindSessionToReadAsync(outcome, ct);
        if (sessionId is not null)
        {
            await HintAsync(call.Host, sessionId, ct);
        }

        if (!await IsFirstDeliveryAsync(call.Store, outcome, ct))
        {
            _logger.LogInformation("Stripe event {EventId} was delivered again and is ignored", outcome.EventId);
            return Text(200, Acknowledged);
        }

        var level = RequiresAttention(outcome.Kind) ? LogLevel.Warning : LogLevel.Information;
        _logger.Log(
            level,
            "Stripe event {EventId} verified: {Kind} for session {SessionId} and payment intent {PaymentIntentId}",
            outcome.EventId,
            outcome.Kind,
            outcome.SessionId,
            outcome.PaymentIntentId);
        return Text(200, Acknowledged);
    }

    /// <summary>
    /// Records an event in the plugin store and tells whether this is the first time it was seen. The write is one atomic
    /// step with a time to live, so two simultaneous deliveries cannot both pass and an old marker expires instead of
    /// filling the store's key quota. When the host's store cannot do that, or its quota is full, the event is treated as
    /// new: nothing here changes a payment, so the worst case is one extra log line.
    /// </summary>
    /// <param name="store">The plugin store of the call.</param>
    /// <param name="outcome">The verified event; it carries an event id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns><see langword="false"/> only when the store holds the event already.</returns>
    private async Task<bool> IsFirstDeliveryAsync(IPluginStore store, StripeWebhookOutcome outcome, CancellationToken ct)
    {
        if (store is not IPluginStoreAdvanced advanced)
        {
            _logger.LogWarning("The host's plugin store cannot expire keys, so Stripe events are not recorded and a redelivery is not detected");
            return true;
        }

        // Written only after the signature held, so an unsigned request can never fill the plugin's store quota.
        try
        {
            return await advanced.SetIfAbsentAsync(
                EventKeyPrefix + outcome.EventId, $"{outcome.Kind};{outcome.SessionId}", EventRetention, ct);
        }
        catch (PluginStoreQuotaException)
        {
            // Stripe must still get its 200, or it keeps retrying an event the plugin cannot record.
            _logger.LogWarning("The plugin store is full, so Stripe event {EventId} is not recorded", outcome.EventId);
            return true;
        }
    }

    /// <summary>
    /// Finds the order the host should read after an event: the session of a session event, or, for a dispute that was decided
    /// and a refund that changed, the session the event's payment intent was made for (the host has no other way to learn
    /// that a payment was taken back or that a refund failed).
    /// </summary>
    /// <param name="outcome">The verified event.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The Checkout Session id, or null when the event needs no read or names no session.</returns>
    private async Task<string?> FindSessionToReadAsync(StripeWebhookOutcome outcome, CancellationToken ct)
    {
        if (AsksForARead(outcome.Kind))
        {
            return StripeIds.IsCheckoutSession(outcome.SessionId) ? outcome.SessionId : null;
        }

        if (!ChangesAnOrder(outcome.Kind) || _api is null || !StripeIds.IsPaymentIntent(outcome.PaymentIntentId))
        {
            return null;
        }

        // A failure is not caught: the endpoint then answers with an error and Stripe sends the event again.
        return await _api.FindCheckoutSessionIdAsync(outcome.PaymentIntentId!, ct);
    }

    /// <summary>
    /// Tells the host that a Checkout Session probably changed, so it reads the order now. It only hints: the host
    /// reads the status itself and may ignore the request. A host that cannot take it is not asked.
    /// </summary>
    /// <param name="host">The host API of the call.</param>
    /// <param name="sessionId">The Checkout Session id, which is the gateway order id the host stored.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A task that completes when the host has taken the request, or at once when it cannot.</returns>
    private async Task HintAsync(IPluginHostApi host, string sessionId, CancellationToken ct)
    {
        if (host is not IPluginHostPaymentApi paymentHost)
        {
            _logger.LogInformation("The host cannot be asked to read an order, so the payment waits for its own read");
            return;
        }

        // A failure is not caught: the endpoint then answers with an error and Stripe sends the event again.
        await paymentHost.RequestOrderReadAsync(sessionId, ct);
    }

    /// <summary>Tells whether an event is one after which the host is asked to read the order.</summary>
    /// <param name="kind">What the event means.</param>
    /// <returns>
    /// <see langword="true"/> for a session that was paid, whose delayed payment failed or that expired; a session that
    /// only finished with the money still to come changes nothing, and the other events carry no session.
    /// </returns>
    private static bool AsksForARead(StripeEventKind kind)
    {
        return kind is StripeEventKind.SessionPaid
            or StripeEventKind.SessionPaymentFailed
            or StripeEventKind.SessionExpired;
    }

    /// <summary>Tells whether an event is one that can change what the host reads for an order, though it names no session.</summary>
    /// <param name="kind">What the event means.</param>
    /// <returns><see langword="true"/> for a decided dispute (the payment may be taken back) and for a refund that failed or changed.</returns>
    private static bool ChangesAnOrder(StripeEventKind kind)
    {
        return kind is StripeEventKind.DisputeClosed
            or StripeEventKind.RefundFailed
            or StripeEventKind.RefundUpdated;
    }

    /// <summary>Tells whether an event is one an operator should look at, so it is logged as a warning.</summary>
    /// <param name="kind">What the event means.</param>
    /// <returns><see langword="true"/> for a dispute, a failed refund, a failed payment and a failed save of a method.</returns>
    private static bool RequiresAttention(StripeEventKind kind)
    {
        return kind is StripeEventKind.DisputeCreated
            or StripeEventKind.DisputeClosed
            or StripeEventKind.RefundFailed
            or StripeEventKind.PaymentFailed
            or StripeEventKind.SetupFailed;
    }

    /// <summary>Finds a request header by its name; the host's header map ignores the case of a name.</summary>
    /// <param name="call">The forwarded call.</param>
    /// <param name="name">The header name.</param>
    /// <returns>The first value of the header, or null when it was not sent.</returns>
    private static string? FindHeader(PluginCall call, string name)
    {
        return call.Headers.TryGetValue(name, out var values) ? values.FirstOrDefault() : null;
    }

    /// <summary>Builds a plain text answer.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="body">The text.</param>
    /// <returns>The raw reply.</returns>
    private static PluginReply Text(int status, string body)
    {
        return PluginReply.Raw(status, Encoding.UTF8.GetBytes(body), TextPlain);
    }
}
