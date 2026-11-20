using System.Text;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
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
/// The SDK offers a callback no way to settle a payment: it carries no client and no payment hook. A payment settles
/// through <see cref="StripePaymentGateway.GetStatusAsync(string, CancellationToken)"/>, which the host's reconciliation polls and which always
/// reads Stripe's own state. The verified event is therefore logged and recorded once in the plugin store, for a limited
/// time, which makes a redelivery a visible no-op; it never decides a payment's state by itself. Disputes, failed
/// refunds and failed payments are logged as warnings, since the host has no way to receive them.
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

    /// <summary>Structured logger; it never receives a header or a body.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StripeWebhookEndpoint"/> class.</summary>
    /// <param name="secret">The webhook signing secret (<c>whsec_...</c>), or null or white space when none is saved.</param>
    /// <param name="reader">Reads the payload of a verified event.</param>
    /// <param name="clock">The clock the signature timestamp is checked against.</param>
    /// <param name="logger">Structured logger.</param>
    public StripeWebhookEndpoint(string? secret, IStripeEventReader reader, TimeProvider clock, ILogger logger)
    {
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
