using System.Text;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>
/// The webhook as the host delivers it: a callback call with the raw body and the headers, answered with a plain
/// acknowledgement. A valid delivery is accepted and recorded once, a forged or stale one is refused, a redelivery
/// is a no-op and an event the plugin does not act on is acknowledged so Stripe stops sending it.
/// </summary>
public sealed class StripeWebhookEndpointTests
{
    /// <summary>A paid Checkout Session event.</summary>
    private const string PaidEvent =
        """{"id":"evt_1","type":"checkout.session.completed","data":{"object":{"id":"cs_test_1","payment_status":"paid","payment_intent":"pi_1","client_reference_id":"INV7-1","amount_total":1001,"currency":"usd"}}}""";

    /// <summary>The instant the gateway clock reads.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The gateway, its Stripe stand-in and its log.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>The plugin store the call carries.</summary>
    private readonly FakePluginStore _store = new();

    /// <summary>Builds the callback call the host would forward.</summary>
    /// <param name="body">The raw body.</param>
    /// <param name="signature">The <c>Stripe-Signature</c> header value, or null to send none.</param>
    /// <param name="area">The area the call is made through.</param>
    /// <param name="route">The declared route that matched.</param>
    /// <param name="store">The store the host hands the call; the fake store of the test when null.</param>
    /// <param name="host">
    /// The host API the call carries; a host that cannot be asked to read an order when null.
    /// </param>
    /// <returns>The call.</returns>
    private PluginCall CallWith(
        string body,
        string? signature,
        PluginArea area = PluginArea.Callback,
        string route = "/webhook",
        IPluginStore? store = null,
        IPluginHostApi? host = null)
    {
        var headers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Type"] = ["application/json"],
        };
        if (signature is not null)
        {
            // The host forwards names in whatever case the sender used.
            headers["stripe-signature"] = [signature];
        }

        return new PluginCall
        {
            Area = area,
            Method = PluginRouteMethod.Post,
            Route = route,
            Language = "en",
            Caller = new PluginCaller { UserRef = "callback" },
            Host = host ?? new FakePluginHost(),
            Store = store ?? _store,
            Headers = headers,
            Body = Encoding.UTF8.GetBytes(body),
            ContentType = "application/json",
        };
    }

    /// <summary>Signs a body with the webhook secret at a given time.</summary>
    /// <param name="body">The body to sign.</param>
    /// <param name="signedAt">The signing time.</param>
    /// <returns>The header value.</returns>
    private static string Sign(string body, DateTimeOffset signedAt)
    {
        return StripeWebhookSignatureTests.HeaderFor(body, signedAt, StripeGatewayHarness.WebhookSecret);
    }

    /// <summary>Delivers a body to a gateway whose clock reads <see cref="Now"/>.</summary>
    /// <param name="call">The call.</param>
    /// <returns>The reply.</returns>
    private Task<PluginReply> DeliverAsync(PluginCall call)
    {
        return _harness.Create(clock: new FixedTimeProvider(Now)).HandleAsync(call, CancellationToken.None);
    }

    /// <summary>Reads the text of a raw reply.</summary>
    /// <param name="reply">The reply.</param>
    /// <returns>The body as text.</returns>
    private static string TextOf(PluginReply reply)
    {
        return Encoding.UTF8.GetString(reply.RawBody.Span);
    }

    /// <summary>A correctly signed event is accepted with a plain 200, and recorded once under its event id.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_AcceptsAValidSignatureAsync()
    {
        var reply = await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now)));

        reply.Kind.Should().Be(PluginReplyKind.Raw);
        reply.Status.Should().Be(200);
        reply.ContentType.Should().StartWith("text/plain");
        TextOf(reply).Should().Be("OK");
        _store.Values.Should().ContainKey("stripe:event:evt_1");
    }

    /// <summary>A wrong signature is refused with a plain 400 that says nothing about why, and nothing is recorded.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_RefusesAnInvalidSignatureAsync()
    {
        var forged = StripeWebhookSignatureTests.HeaderFor(PaidEvent, Now, "whsec_someone_elses_secret");

        var reply = await DeliverAsync(CallWith(PaidEvent, forged));

        reply.Kind.Should().Be(PluginReplyKind.Raw);
        reply.Status.Should().Be(400);
        reply.ContentType.Should().StartWith("text/plain");
        TextOf(reply).Should().Be("Invalid signature");
        _store.Writes.Should().Be(0);
    }

    /// <summary>A request without the signature header is refused.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_RefusesARequestWithoutASignatureAsync()
    {
        var reply = await DeliverAsync(CallWith(PaidEvent, null));

        reply.Status.Should().Be(400);
        _store.Writes.Should().Be(0);
    }

    /// <summary>A body changed after it was signed fails the check, so the signature covers the exact bytes received.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_RefusesABodyChangedAfterSigningAsync()
    {
        var signature = Sign(PaidEvent, Now);

        var reply = await DeliverAsync(CallWith(PaidEvent.Replace("1001", "1"), signature));

        reply.Status.Should().Be(400);
        _store.Writes.Should().Be(0);
    }

    /// <summary>A genuine delivery captured and sent again after the tolerance has passed is refused as a replay.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_RefusesAStaleTimestampAsync()
    {
        var reply = await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now.AddMinutes(-10))));

        reply.Status.Should().Be(400);
        _store.Writes.Should().Be(0);
    }

    /// <summary>The same event delivered twice is acknowledged both times but recorded once, so a redelivery changes nothing.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_AcknowledgesARedeliveryWithoutRecordingItAgainAsync()
    {
        var gateway = _harness.Create(clock: new FixedTimeProvider(Now));
        var call = CallWith(PaidEvent, Sign(PaidEvent, Now));

        var first = await gateway.HandleAsync(call, CancellationToken.None);
        var second = await gateway.HandleAsync(call, CancellationToken.None);

        first.Status.Should().Be(200);
        second.Status.Should().Be(200);
        TextOf(second).Should().Be("OK");
        _store.Writes.Should().Be(1);
    }

    /// <summary>An event type the plugin does not act on is acknowledged with 200, so Stripe does not retry it, and is not recorded.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_AcknowledgesAnUnknownEventTypeAsync()
    {
        const string body = """{"id":"evt_9","type":"customer.created","data":{"object":{"id":"cus_1"}}}""";

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now)));

        reply.Status.Should().Be(200);
        TextOf(reply).Should().Be("OK");
        _store.Writes.Should().Be(0);
    }

    /// <summary>
    /// A completed Checkout Session in setup mode, for a session the host never opened, is acknowledged and changes
    /// nothing: it carries no payment, no amount and no order, and the plugin calls nothing in answer.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_IgnoresASetupSessionOfAnUnknownSessionSafelyAsync()
    {
        const string body =
            """{"id":"evt_8","type":"checkout.session.completed","data":{"object":{"id":"cs_test_setup_unknown","mode":"setup","status":"complete","payment_status":"no_payment_required","customer":"cus_Unknown9","setup_intent":"seti_Unknown9"}}}""";

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now)));

        reply.Status.Should().Be(200);
        TextOf(reply).Should().Be("OK");
        _harness.Stripe.Requests.Should().BeEmpty();
        _store.Values["stripe:event:evt_8"].Should().Be("SessionPending;cs_test_setup_unknown");
    }

    /// <summary>With no webhook secret saved nothing can be verified, so every delivery is refused.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_RefusesEveryDeliveryWhenNoSecretIsSavedAsync()
    {
        var gateway = _harness.Create(new() { ["integration:stripe:webhook_secret"] = null }, new FixedTimeProvider(Now));

        var reply = await gateway.HandleAsync(CallWith(PaidEvent, Sign(PaidEvent, Now)), CancellationToken.None);

        reply.Status.Should().Be(400);
        TextOf(reply).Should().Be("Webhook is not configured");
        _store.Writes.Should().Be(0);
    }

    /// <summary>A call that did not come through the declared callback route gets a problem, never an acknowledgement.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_AnswersAProblemForACallThatIsNotTheCallbackRouteAsync()
    {
        var wrongArea = await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now), PluginArea.Client));
        var wrongRoute = await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now), route: "/other"));

        wrongArea.Kind.Should().Be(PluginReplyKind.Problem);
        wrongRoute.Kind.Should().Be(PluginReplyKind.Problem);
        _store.Writes.Should().Be(0);
    }

    /// <summary>Neither the signing secret nor the body nor the header reaches the log, whichever way a delivery ends.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_NeverWritesTheSecretOrTheBodyToTheLogAsync()
    {
        var gateway = _harness.Create(clock: new FixedTimeProvider(Now));
        var valid = Sign(PaidEvent, Now);

        await gateway.HandleAsync(CallWith(PaidEvent, valid), CancellationToken.None);
        await gateway.HandleAsync(CallWith(PaidEvent, "t=1,v1=00"), CancellationToken.None);

        _harness.Log.Messages.Should().NotBeEmpty().And.OnlyContain(message =>
            !message.Contains(StripeGatewayHarness.WebhookSecret)
            && !message.Contains("client_reference_id")
            && !message.Contains(valid));
    }

    /// <summary>An event is recorded with an expiry inside the store's limit, so old markers never fill the quota.</summary>
    [Fact]
    public async Task Handle_RecordsTheEventWithATimeToLiveAsync()
    {
        await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now)));

        _store.LastTimeToLive.Should().BePositive().And.BeLessThanOrEqualTo(PluginStoreLimits.MaxTimeToLive);
        _store.Values.Should().ContainKey("stripe:event:evt_1");
    }

    /// <summary>A store that is full answers Stripe 200 anyway and the event is still logged, so Stripe stops retrying.</summary>
    [Fact]
    public async Task Handle_AcknowledgesAnEventWhenTheStoreQuotaIsFullAsync()
    {
        _store.QuotaFull = true;

        var reply = await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now)));

        reply.Status.Should().Be(200);
        TextOf(reply).Should().Be("OK");
        _store.Writes.Should().Be(0);
        _harness.Log.Messages.Should().Contain(message => message.Contains("store is full") && message.Contains("evt_1"));
        _harness.Log.Messages.Should().Contain(message => message.Contains("verified"));
    }

    /// <summary>A host store that cannot expire keys gets no never-expiring record: the event is acknowledged and not recorded.</summary>
    [Fact]
    public async Task Handle_AcknowledgesAnEventWithoutRecordingItWhenTheStoreCannotExpireKeysAsync()
    {
        var plain = new PlainPluginStore();

        var reply = await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now), store: plain));

        reply.Status.Should().Be(200);
        plain.Writes.Should().Be(0);
        _harness.Log.Messages.Should().Contain(message => message.Contains("cannot expire keys"));
    }

    /// <summary>The signature header is found by its name whatever case the sender used, with a plain lookup.</summary>
    [Theory]
    [InlineData("Stripe-Signature")]
    [InlineData("stripe-signature")]
    [InlineData("STRIPE-SIGNATURE")]
    public async Task Handle_FindsTheSignatureHeaderInAnyCaseAsync(string name)
    {
        var call = CallWith(PaidEvent, null);
        var headers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [name] = [Sign(PaidEvent, Now)],
        };
        var signed = new PluginCall
        {
            Area = call.Area,
            Method = call.Method,
            Route = call.Route,
            Language = call.Language,
            Caller = call.Caller,
            Host = call.Host,
            Store = call.Store,
            Headers = headers,
            Body = call.Body,
            ContentType = call.ContentType,
        };

        var reply = await DeliverAsync(signed);

        reply.Status.Should().Be(200);
    }

    /// <summary>
    /// The events the host cannot receive are recorded once and acknowledged, and the ones an operator must look at
    /// are logged as warnings with the ids that find them in the Stripe dashboard.
    /// </summary>
    /// <param name="type">The Stripe event type.</param>
    /// <param name="payload">The <c>data.object</c> of the event.</param>
    /// <param name="recorded">The value expected in the store.</param>
    [Theory]
    [InlineData("charge.dispute.created", """{"id":"dp_1","payment_intent":"pi_1","amount":1001,"currency":"usd"}""", "DisputeCreated;")]
    [InlineData("charge.dispute.closed", """{"id":"dp_1","payment_intent":"pi_1","amount":1001,"currency":"usd"}""", "DisputeClosed;")]
    [InlineData("refund.failed", """{"id":"re_1","payment_intent":"pi_1","amount":500,"currency":"usd"}""", "RefundFailed;")]
    [InlineData("refund.updated", """{"id":"re_1","payment_intent":"pi_1","amount":500,"currency":"usd"}""", "RefundUpdated;")]
    [InlineData("payment_intent.payment_failed", """{"id":"pi_1","amount":1001,"currency":"usd"}""", "PaymentFailed;")]
    [InlineData("setup_intent.succeeded", """{"id":"seti_1"}""", "SetupSucceeded;")]
    [InlineData("setup_intent.setup_failed", """{"id":"seti_1"}""", "SetupFailed;")]
    public async Task Handle_RecordsAndAcknowledgesTheDisputeRefundAndSetupEventsAsync(string type, string payload, string recorded)
    {
        var body = "{\"id\":\"evt_7\",\"type\":\"" + type + "\",\"data\":{\"object\":" + payload + "}}";

        // A decided dispute and a refund look up their session to hint the host; a session that exists makes no difference here.
        _harness.Stripe.Enqueue("""{"object":"list","data":[],"has_more":false}""");

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now)));

        reply.Status.Should().Be(200);
        _store.Values["stripe:event:evt_7"].Should().Be(recorded);
        _harness.Log.Messages.Should().Contain(message => message.Contains("evt_7") && message.Contains("verified"));
    }

    /// <summary>
    /// Builds a signed Checkout Session event of a type, for the session <c>cs_test_1</c> unless another id is named.
    /// </summary>
    /// <param name="type">The Stripe event type.</param>
    /// <param name="paymentStatus">The payment status of the session.</param>
    /// <param name="sessionId">The session id.</param>
    /// <returns>The body.</returns>
    private static string SessionEvent(string type, string paymentStatus, string sessionId = "cs_test_1")
    {
        return "{\"id\":\"evt_3\",\"type\":\"" + type + "\",\"data\":{\"object\":{\"id\":\"" + sessionId
            + "\",\"payment_status\":\"" + paymentStatus + "\",\"amount_total\":1001,\"currency\":\"usd\"}}}";
    }

    /// <summary>
    /// A session that was paid, whose delayed payment failed or that expired makes the plugin ask the host to read that
    /// order once, by the session id the host stored; the answer to Stripe is still the plain acknowledgement.
    /// </summary>
    /// <param name="type">The Stripe event type.</param>
    /// <param name="paymentStatus">The payment status of the session.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("checkout.session.completed", "paid")]
    [InlineData("checkout.session.async_payment_succeeded", "paid")]
    [InlineData("checkout.session.async_payment_failed", "unpaid")]
    [InlineData("checkout.session.expired", "unpaid")]
    public async Task Handle_AsksTheHostToReadTheOrderOfASettledSessionAsync(string type, string paymentStatus)
    {
        var host = new RecordingPaymentHost();
        var body = SessionEvent(type, paymentStatus);

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now), host: host));

        reply.Status.Should().Be(200);
        host.Requested.Should().Equal("cs_test_1");
    }

    /// <summary>
    /// A session that only finished with the money still to come, and the events that carry no session, send no hint,
    /// because nothing about an order changed that the host could read.
    /// </summary>
    /// <param name="type">The Stripe event type.</param>
    /// <param name="payload">The <c>data.object</c> of the event.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("checkout.session.completed", """{"id":"cs_test_1","payment_status":"unpaid"}""")]
    [InlineData("charge.refunded", """{"id":"ch_1","payment_intent":"pi_1","amount_refunded":500,"currency":"usd"}""")]
    [InlineData("charge.dispute.created", """{"id":"dp_1","payment_intent":"pi_1","amount":1001,"currency":"usd"}""")]
    [InlineData("payment_intent.payment_failed", """{"id":"pi_1","amount":1001,"currency":"usd"}""")]
    [InlineData("setup_intent.succeeded", """{"id":"seti_1"}""")]
    [InlineData("customer.created", """{"id":"cus_1"}""")]
    public async Task Handle_SendsNoHintForAnEventThatChangesNoOrderAsync(string type, string payload)
    {
        var host = new RecordingPaymentHost();
        var body = "{\"id\":\"evt_4\",\"type\":\"" + type + "\",\"data\":{\"object\":" + payload + "}}";

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now), host: host));

        reply.Status.Should().Be(200);
        host.Requested.Should().BeEmpty();
    }

    /// <summary>
    /// A decided dispute and a refund that failed or changed name only a payment intent, so the plugin finds the session it
    /// was made for and asks the host to read that order, which is how a lost dispute and a failed refund reach the host.
    /// </summary>
    /// <param name="type">The Stripe event type.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("charge.dispute.closed")]
    [InlineData("refund.failed")]
    [InlineData("refund.updated")]
    public async Task Handle_AsksTheHostToReadTheOrderOfTheDisputeOrRefundAsync(string type)
    {
        var host = new RecordingPaymentHost();
        var body = "{\"id\":\"evt_8\",\"type\":\"" + type + "\",\"data\":{\"object\":{\"id\":\"x_1\",\"payment_intent\":\"pi_1\",\"amount\":500,\"currency\":\"usd\"}}}";
        _harness.Stripe.Enqueue("""{"object":"list","data":[{"id":"cs_test_1"}],"has_more":false}""");

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now), host: host));

        reply.Status.Should().Be(200);
        host.Requested.Should().Equal("cs_test_1");
        _harness.Stripe.Requests.Single().Path.Should().Be("/v1/checkout/sessions?payment_intent=pi_1&limit=1");
    }

    /// <summary>A payment made with a saved method has no session, so a dispute on it sends no hint.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_SendsNoHintWhenThePaymentIntentHasNoSessionAsync()
    {
        var host = new RecordingPaymentHost();
        var body = """{"id":"evt_9","type":"charge.dispute.closed","data":{"object":{"id":"dp_1","payment_intent":"pi_1","amount":500,"currency":"usd"}}}""";
        _harness.Stripe.Enqueue("""{"object":"list","data":[],"has_more":false}""");

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now), host: host));

        reply.Status.Should().Be(200);
        host.Requested.Should().BeEmpty();
    }

    /// <summary>A payment intent id of the wrong shape is never put into a request to Stripe.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_DoesNotLookUpAPaymentIntentOfTheWrongShapeAsync()
    {
        var host = new RecordingPaymentHost();
        var body = """{"id":"evt_10","type":"charge.dispute.closed","data":{"object":{"id":"dp_1","payment_intent":"pi_1&x=y","amount":500,"currency":"usd"}}}""";

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now), host: host));

        reply.Status.Should().Be(200);
        _harness.Stripe.Requests.Should().BeEmpty();
        host.Requested.Should().BeEmpty();
    }

    /// <summary>A session id that is not a Checkout Session id is never handed to the host.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_SendsNoHintForASessionIdOfTheWrongShapeAsync()
    {
        var host = new RecordingPaymentHost();
        var body = SessionEvent("checkout.session.completed", "paid", "cs_a/b");

        var reply = await DeliverAsync(CallWith(body, Sign(body, Now), host: host));

        reply.Status.Should().Be(200);
        host.Requested.Should().BeEmpty();
    }

    /// <summary>
    /// A delivery that fails verification sends no hint, so a forger cannot make the plugin ask the host anything.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_SendsNoHintForARefusedDeliveryAsync()
    {
        var host = new RecordingPaymentHost();
        var forged = StripeWebhookSignatureTests.HeaderFor(PaidEvent, Now, "whsec_someone_elses_secret");

        var reply = await DeliverAsync(CallWith(PaidEvent, forged, host: host));

        reply.Status.Should().Be(400);
        host.Requested.Should().BeEmpty();
    }

    /// <summary>
    /// A redelivery still sends the hint: it is safe to repeat, and a retry after a failed first attempt must deliver
    /// it instead of being swallowed by the marker of the event.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_SendsTheHintAgainForARedeliveryAsync()
    {
        var host = new RecordingPaymentHost();
        var gateway = _harness.Create(clock: new FixedTimeProvider(Now));
        var call = CallWith(PaidEvent, Sign(PaidEvent, Now), host: host);

        await gateway.HandleAsync(call, CancellationToken.None);
        var second = await gateway.HandleAsync(call, CancellationToken.None);

        second.Status.Should().Be(200);
        host.Requested.Should().Equal("cs_test_1", "cs_test_1");
        _store.Writes.Should().Be(1);
    }

    /// <summary>
    /// A host that cannot be asked to read an order is not asked: Stripe still gets its 200 and the event is recorded.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_AcknowledgesASettledSessionWhenTheHostCannotBeAskedAsync()
    {
        var reply = await DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now)));

        reply.Status.Should().Be(200);
        _store.Values.Should().ContainKey("stripe:event:evt_1");
        _harness.Log.Messages.Should().Contain(message => message.Contains("cannot be asked to read an order"));
    }

    /// <summary>
    /// A host that fails the request fails the endpoint, so Stripe delivers the event again, and nothing is recorded
    /// for the event, so the retry is not taken for a redelivery.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Handle_LetsAFailureOfTheHostSurfaceAndRecordsNothingAsync()
    {
        var host = new RecordingPaymentHost { Failure = new InvalidOperationException("The host is down.") };

        var act = () => DeliverAsync(CallWith(PaidEvent, Sign(PaidEvent, Now), host: host));

        await act.Should().ThrowAsync<InvalidOperationException>();
        _store.Writes.Should().Be(0);
    }
}
