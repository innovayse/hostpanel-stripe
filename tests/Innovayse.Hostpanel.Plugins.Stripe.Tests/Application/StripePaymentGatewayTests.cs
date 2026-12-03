using System.Net;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;
using Microsoft.Extensions.Configuration;
using Innovayse.Hostpanel.Plugins.Stripe.Application;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>
/// <see cref="StripePaymentGateway"/> against an in-process stand-in for the Stripe API: the amounts it sends and
/// reads, the idempotency keys it attaches, how a session maps to a payment state, and that the secret key never
/// reaches a log.
/// </summary>
public sealed class StripePaymentGatewayTests
{
    /// <summary>A secret key that is distinctive enough to find in a log if it ever leaks.</summary>
    private const string SecretKey = "sk_test_UNIQUE_MARKER_123";

    /// <summary>A Checkout Session body in the shape Stripe answers with, unpaid and open.</summary>
    private const string OpenSession =
        """{"id":"cs_test_1","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/cs_test_1","status":"open","payment_status":"unpaid","payment_intent":null,"amount_total":1001,"currency":"usd"}""";

    /// <summary>A Checkout Session body in the shape Stripe answers with, paid.</summary>
    private const string PaidSession =
        """{"id":"cs_test_1","object":"checkout.session","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":1001,"currency":"usd"}""";

    /// <summary>The stand-in for the Stripe API.</summary>
    private readonly StubStripeHandler _stripe = new();

    /// <summary>The logger every gateway built by this test writes to.</summary>
    private readonly CapturingLogger _logger = new();

    /// <summary>Builds a gateway wired to the stand-in API.</summary>
    /// <param name="overrides">Settings that replace or add to the defaults; a null value removes the setting.</param>
    /// <returns>The gateway under test.</returns>
    private StripePaymentGateway CreateGateway(Dictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["integration:stripe:secret_key"] = SecretKey,
            ["integration:stripe:currency"] = "USD",
        };
        foreach (var (key, value) in overrides ?? [])
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new StripePaymentGateway(configuration, new TypedLogger(_logger), new HttpClient(_stripe));
    }

    /// <summary>Builds a payment instruction.</summary>
    /// <param name="amountMinor">The amount in minor units.</param>
    /// <param name="language">The requested page language.</param>
    /// <returns>The instruction.</returns>
    private static PaymentInstruction Instruction(long amountMinor = 1001, string? language = "ru")
    {
        return new PaymentInstruction("INV7-1700000000", amountMinor, "https://portal.example.com/payment/result?invoice=7", "Invoice #7", language);
    }

    /// <summary>A session is opened with the amount in Stripe's units, the return address, the order reference and an idempotency key.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_OpensACheckoutSessionAndReturnsItsPageAsync()
    {
        _stripe.Enqueue(OpenSession);

        var session = await CreateGateway().CreatePaymentAsync(Instruction(), CancellationToken.None);

        session.Should().Be(new PaymentSession("cs_test_1", "https://checkout.stripe.com/c/pay/cs_test_1"));
        var call = _stripe.Requests.Should().ContainSingle().Subject;
        call.Method.Should().Be(HttpMethod.Post);
        call.Host.Should().Be("api.stripe.com");
        call.Path.Should().Be("/v1/checkout/sessions");
        call.Authorization.Should().Be("Bearer " + SecretKey);
        call.StripeVersion.Should().Be(StripeTransport.ApiVersion);
        call.IdempotencyKey.Should().MatchRegex("^checkout-INV7-1700000000-[0-9a-f]{16}$");
        call.Body.Should().Contain("mode=payment")
            .And.Contain("line_items%5B0%5D%5Bprice_data%5D%5Bunit_amount%5D=1001")
            .And.Contain("line_items%5B0%5D%5Bprice_data%5D%5Bcurrency%5D=usd")
            .And.Contain("client_reference_id=INV7-1700000000")
            .And.Contain("success_url=https%3A%2F%2Fportal.example.com%2Fpayment%2Fresult%3Finvoice%3D7")
            .And.Contain("locale=ru");
    }

    /// <summary>
    /// A payment that asks to save the method and names a customer is opened for that customer with the card kept for
    /// off session use, and the customer is part of the idempotency key.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_SaveMethodWithACustomer_AttachesTheCardToThatCustomerAsync()
    {
        _stripe.Enqueue(OpenSession);
        _stripe.Enqueue(OpenSession);

        await CreateGateway().CreatePaymentAsync(
            Instruction() with { SavePaymentMethod = true, CustomerRef = "cus_Test1" }, CancellationToken.None);
        await CreateGateway().CreatePaymentAsync(Instruction(), CancellationToken.None);

        var saving = _stripe.Requests[0];
        saving.Body.Should().Contain("customer=cus_Test1")
            .And.Contain("payment_intent_data%5Bsetup_future_usage%5D=off_session");
        saving.IdempotencyKey.Should().NotBe(_stripe.Requests[1].IdempotencyKey);
    }

    /// <summary>
    /// Without a request to save the method the customer is never put on the session, so a one-off payment cannot
    /// leave a card on a customer.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_ACustomerWithoutSaveMethod_IsAPlainPaymentAsync()
    {
        _stripe.Enqueue(OpenSession);

        await CreateGateway().CreatePaymentAsync(
            Instruction() with { SavePaymentMethod = false, CustomerRef = "cus_Test1" }, CancellationToken.None);

        _stripe.Requests.Should().ContainSingle().Which.Body
            .Should().NotContain("customer=").And.NotContain("setup_future_usage");
    }

    /// <summary>
    /// A save request whose customer reference is missing or is not a Stripe customer id opens a plain payment, so a
    /// value of another shape never reaches the request.
    /// </summary>
    /// <param name="customerRef">A missing or malformed customer reference.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("client-7")]
    [InlineData("pm_Test1")]
    [InlineData("cus_Test1&amount=1")]
    public async Task CreatePaymentAsync_SaveMethodWithoutAValidCustomer_IsAPlainPaymentAsync(string? customerRef)
    {
        _stripe.Enqueue(OpenSession);

        await CreateGateway().CreatePaymentAsync(
            Instruction() with { SavePaymentMethod = true, CustomerRef = customerRef }, CancellationToken.None);

        _stripe.Requests.Should().ContainSingle().Which.Body
            .Should().NotContain("customer=").And.NotContain("setup_future_usage");
    }

    /// <summary>A currency Stripe prices differently from ISO has its amount converted on the way out.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_SendsStripeUnitsForIskAsync()
    {
        _stripe.Enqueue(OpenSession);

        await CreateGateway(new() { ["integration:stripe:currency"] = "ISK" })
            .CreatePaymentAsync(Instruction(1500), CancellationToken.None);

        _stripe.Requests.Should().ContainSingle().Which.Body
            .Should().Contain("unit_amount%5D=150000").And.Contain("currency%5D=isk");
    }

    /// <summary>A language Stripe's page does not offer is left to Stripe's own detection.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_FallsBackToAutoForAnUnsupportedLanguageAsync()
    {
        _stripe.Enqueue(OpenSession);

        await CreateGateway().CreatePaymentAsync(Instruction(language: "hy"), CancellationToken.None);

        _stripe.Requests.Should().ContainSingle().Which.Body.Should().Contain("locale=auto");
    }

    /// <summary>A session Stripe opens without a page address is a failure, not an empty redirect.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_RefusesASessionWithoutAPageAsync()
    {
        _stripe.Enqueue("""{"id":"cs_test_2","status":"open","payment_status":"unpaid"}""");

        var act = () => CreateGateway().CreatePaymentAsync(Instruction(), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>A refusal from Stripe surfaces as an exception carrying only the status, type and code.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_RaisesStripeErrorsWithoutTheirMessageAsync()
    {
        _stripe.Enqueue(
            HttpStatusCode.BadRequest,
            """{"error":{"type":"invalid_request_error","code":"parameter_invalid_integer","message":"leaky detail sk_test_UNIQUE_MARKER_123"}}""");

        var act = () => CreateGateway().CreatePaymentAsync(Instruction(), CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;
        thrown.HttpStatus.Should().Be(400);
        thrown.ErrorType.Should().Be("invalid_request_error");
        thrown.ErrorCode.Should().Be("parameter_invalid_integer");
        thrown.Message.Should().NotContain("leaky").And.NotContain(SecretKey);
    }

    /// <summary>No secret key, or a key that is not a secret key, refuses before any request is made.</summary>
    /// <param name="key">The saved key, or null for none.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pk_test_publishable")]
    public async Task CreatePaymentAsync_RefusesWithoutAUsableSecretKeyAsync(string? key)
    {
        var act = () => CreateGateway(new() { ["integration:stripe:secret_key"] = key })
            .CreatePaymentAsync(Instruction(), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A plain http return address is refused before any request is made: the payer comes back carrying the order.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_RefusesAPlainHttpReturnAddressAsync()
    {
        var act = () => CreateGateway().CreatePaymentAsync(
            new PaymentInstruction("INV1", 100, "http://portal.example.com/payment/result", null, null), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>An amount a three-decimal currency cannot carry is refused before any request, not rounded.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_RefusesAnAmountTheCurrencyCannotCarryAsync()
    {
        var act = () => CreateGateway(new() { ["integration:stripe:currency"] = "KWD" })
            .CreatePaymentAsync(Instruction(1234), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A changed amount opens under a new idempotency key, so a stale session is never replayed.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_UsesANewKeyWhenTheAmountChangesAsync()
    {
        _stripe.Enqueue(OpenSession);
        _stripe.Enqueue(OpenSession);
        var gateway = CreateGateway();

        await gateway.CreatePaymentAsync(Instruction(1001), CancellationToken.None);
        await gateway.CreatePaymentAsync(Instruction(2002), CancellationToken.None);

        _stripe.Requests.Select(request => request.IdempotencyKey).Distinct().Should().HaveCount(2);
    }

    /// <summary>A connection failure surfaces as the plugin's own exception, without the transport detail.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_WrapsATransportFailureAsync()
    {
        _stripe.EnqueueFailure(new HttpRequestException("connect failed to https://api.stripe.com"));

        var act = () => CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;
        thrown.ErrorType.Should().Be("transport_error");
        thrown.HttpStatus.Should().Be(0);
        thrown.Message.Should().NotContain("connect failed");
    }

    /// <summary>A client timeout surfaces as the plugin's own exception; a caller's cancellation does not.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_WrapsATimeoutButNotACancellationAsync()
    {
        _stripe.EnqueueFailure(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout."));
        _stripe.EnqueueFailure(new TaskCanceledException("cancelled"));
        var gateway = CreateGateway();
        using var cancelled = new CancellationTokenSource();

        var timeout = () => gateway.GetStatusAsync("cs_test_1", CancellationToken.None);
        (await timeout.Should().ThrowAsync<StripeApiException>()).Which.ErrorType.Should().Be("timeout");

        await cancelled.CancelAsync();
        var caller = () => gateway.GetStatusAsync("cs_test_1", cancelled.Token);
        await caller.Should().ThrowAsync<OperationCanceledException>();
    }

    /// <summary>A success answer that is not a session surfaces as the plugin's own exception, not a JSON exception.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_WrapsAMalformedSessionAsync()
    {
        _stripe.Enqueue("""{"object":"checkout.session"}""");

        var act = () => CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.ErrorType.Should().Be("invalid_response");
    }

    /// <summary>A non-positive amount or a relative return address is refused before any request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentAsync_RefusesABadInstructionAsync()
    {
        var gateway = CreateGateway();

        var zero = () => gateway.CreatePaymentAsync(Instruction(0), CancellationToken.None);
        var relative = () => gateway.CreatePaymentAsync(
            new PaymentInstruction("INV1", 100, "/payment/result", null, null), CancellationToken.None);

        await zero.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await relative.Should().ThrowAsync<ArgumentException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A paid session reports the payment intent as the transaction, with the amount and currency Stripe took.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_MapsAPaidSessionAsync()
    {
        _stripe.Enqueue(PaidSession);

        var status = await CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Paid);
        status.TransactionId.Should().Be("pi_1");
        status.AmountMinor.Should().Be(1001);
        status.Currency.Should().Be("840");
        _stripe.Requests.Should().ContainSingle().Which.Path.Should().Be("/v1/checkout/sessions/cs_test_1?expand%5B%5D=payment_intent.latest_charge.dispute");
    }

    /// <summary>The amount of a session Stripe prices in its own units is reported back in ISO minor units.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_ReadsAmountsBackInIsoMinorUnitsAsync()
    {
        _stripe.Enqueue("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":150000,"currency":"isk"}""");

        var status = await CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.AmountMinor.Should().Be(1500);
        status.Currency.Should().Be("352");
    }

    /// <summary>
    /// A session Stripe calls paid without a positive amount, without a currency the plugin offers, or under another
    /// session id is held as pending with a warning, so the host never settles an invoice on an unchecked sum.
    /// </summary>
    /// <param name="body">The Checkout Session body Stripe answers with.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","currency":"usd"}""")]
    [InlineData("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":0,"currency":"usd"}""")]
    [InlineData("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":1001}""")]
    [InlineData("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":1001,"currency":"xxx"}""")]
    [InlineData("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":-1001,"currency":"usd"}""")]
    [InlineData("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":150050,"currency":"isk"}""")]
    [InlineData("""{"id":"cs_test_2","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":1001,"currency":"usd"}""")]
    public async Task GetStatusAsync_HoldsAPaidSessionAsPendingWhenWhatTheHostChecksIsMissingAsync(string body)
    {
        _stripe.Enqueue(body);

        var status = await CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Pending);
        status.TransactionId.Should().BeNull();
        status.AmountMinor.Should().BeNull();
        status.Currency.Should().BeNull();
        _logger.Messages.Should().ContainSingle(message => message.Contains("held as pending"));
    }

    /// <summary>A session Stripe answers without an id is not a session: the read fails and nothing is reported as paid.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_RaisesForASessionWithoutAnIdAsync()
    {
        _stripe.Enqueue("""{"status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":1001,"currency":"usd"}""");

        var act = () => CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>A valid paid session is reported as paid and logs no warning.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_LogsNoWarningForAValidPaidSessionAsync()
    {
        _stripe.Enqueue(PaidSession);

        var status = await CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Paid);
        _logger.Messages.Should().NotContain(message => message.Contains("held as pending"));
    }

    /// <summary>An open unpaid session is pending, and an expired one is declined.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_MapsOpenToPendingAndExpiredToDeclinedAsync()
    {
        _stripe.Enqueue(OpenSession);
        _stripe.Enqueue("""{"id":"cs_test_1","status":"expired","payment_status":"unpaid"}""");
        var gateway = CreateGateway();

        var open = await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);
        var expired = await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);

        open.State.Should().Be(GatewayPaymentState.Pending);
        expired.State.Should().Be(GatewayPaymentState.Declined);
    }

    /// <summary>A completed session whose money has not arrived yet, and a value the plugin does not know, are never read as paid.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_NeverReadsAnUnsettledSessionAsPaidAsync()
    {
        _stripe.Enqueue("""{"id":"cs_test_1","status":"complete","payment_status":"unpaid"}""");
        _stripe.Enqueue("""{"id":"cs_test_1","status":"complete","payment_status":"something_new"}""");
        var gateway = CreateGateway();

        var delayed = await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);
        var unknown = await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);

        delayed.State.Should().Be(GatewayPaymentState.Pending);
        unknown.State.Should().Be(GatewayPaymentState.Pending);
    }

    /// <summary>A session Stripe does not know is declined rather than raised, so a reconciler can settle it.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_MapsAnUnknownSessionToDeclinedAsync()
    {
        _stripe.Enqueue(HttpStatusCode.NotFound, """{"error":{"type":"invalid_request_error","code":"resource_missing"}}""");

        var status = await CreateGateway().GetStatusAsync("cs_test_gone", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Declined);
        status.TransactionId.Should().BeNull();
    }

    /// <summary>An outage is raised, not read as a decline, because nothing is known about the money.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetStatusAsync_RaisesAnOutageAsync()
    {
        _stripe.Enqueue(HttpStatusCode.BadGateway, "<html>bad gateway</html>");

        var act = () => CreateGateway().GetStatusAsync("cs_test_1", CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.HttpStatus.Should().Be(502);
    }

    /// <summary>An id that is not a Checkout Session id never reaches the request path.</summary>
    /// <param name="id">The id passed in.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("")]
    [InlineData("pi_1")]
    [InlineData("cs_test_1/../../v1/customers")]
    [InlineData("cs_test_1?expand=x")]
    public async Task GetStatusAsync_RefusesAMalformedIdAsync(string id)
    {
        var act = () => CreateGateway().GetStatusAsync(id, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A refund reads the session for its payment intent, then refunds that intent with the amount in Stripe's units.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_RefundsThePaymentIntentOfThePaidSessionAsync()
    {
        _stripe.Enqueue(PaidSession);
        _stripe.Enqueue("""{"id":"re_1","object":"refund","status":"succeeded"}""");

        var reference = await CreateGateway().RefundAsync("cs_test_1", 500, CancellationToken.None);

        reference.Should().Be("re_1");
        _stripe.Requests.Should().HaveCount(2);
        var refund = _stripe.Requests[1];
        refund.Method.Should().Be(HttpMethod.Post);
        refund.Path.Should().Be("/v1/refunds");
        refund.Body.Should().Contain("payment_intent=pi_1").And.Contain("amount=500");
    }

    /// <summary>A refund converts with the currency Stripe charged in, not the one configured now.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_UsesTheCurrencyTheSessionWasChargedInAsync()
    {
        _stripe.Enqueue("""{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":"pi_1","amount_total":150000,"currency":"isk"}""");
        _stripe.Enqueue("""{"id":"re_1"}""");

        await CreateGateway().RefundAsync("cs_test_1", 1500, CancellationToken.None);

        _stripe.Requests[1].Body.Should().Contain("amount=150000");
    }

    /// <summary>A session that took no money has nothing to refund, so no refund request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_RefusesASessionThatWasNotPaidAsync()
    {
        _stripe.Enqueue(OpenSession);

        var act = () => CreateGateway().RefundAsync("cs_test_1", 100, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _stripe.Requests.Should().ContainSingle().Which.Path.Should().StartWith("/v1/checkout/sessions/");
    }

    /// <summary>Stripe refusing a refund (already refunded, more than the charge holds) is raised, never reported as done.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_RaisesAStripeRefusalAsync()
    {
        _stripe.Enqueue(PaidSession);
        _stripe.Enqueue(HttpStatusCode.BadRequest, """{"error":{"type":"invalid_request_error","code":"charge_already_refunded"}}""");

        var act = () => CreateGateway().RefundAsync("cs_test_1", 100, CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.ErrorCode.Should().Be("charge_already_refunded");
    }

    /// <summary>A refund of nothing is refused before any request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RefundAsync_RefusesANonPositiveAmountAsync()
    {
        var act = () => CreateGateway().RefundAsync("cs_test_1", 0, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>The gateway reports the numeric code of the configured currency, USD when none is saved.</summary>
    /// <param name="saved">The saved currency, or null.</param>
    /// <param name="expected">The numeric code the host sees.</param>
    [Theory]
    [InlineData(null, "840")]
    [InlineData("EUR", "978")]
    [InlineData("eur", "978")]
    [InlineData("XXX", "000")]
    public void CurrencyCode_ReportsTheConfiguredCurrency(string? saved, string expected)
    {
        var gateway = CreateGateway(new() { ["integration:stripe:currency"] = saved });

        gateway.CurrencyCode.Should().Be(expected);
        ((IPaymentPlugin)gateway).AcceptsCurrency("840").Should().Be(expected == "840");
    }

    /// <summary>Whatever path a call takes, the secret key is in no log message and no exception text.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task Calls_NeverWriteTheSecretKeyToTheLogAsync()
    {
        _stripe.Enqueue(OpenSession);
        _stripe.Enqueue(PaidSession);
        _stripe.Enqueue("""{"id":"re_1"}""");
        _stripe.Enqueue(HttpStatusCode.Unauthorized, """{"error":{"type":"invalid_request_error","message":"Invalid API Key provided: sk_test_UNIQUE_MARKER_123"}}""");
        var gateway = CreateGateway();

        await gateway.CreatePaymentAsync(Instruction(), CancellationToken.None);
        await gateway.RefundAsync("cs_test_1", 100, CancellationToken.None);
        var failure = await Record.ExceptionAsync(() => gateway.GetStatusAsync("cs_test_1", CancellationToken.None));

        _logger.Messages.Should().NotBeEmpty().And.OnlyContain(message => !message.Contains(SecretKey));
        failure.Should().BeOfType<StripeApiException>();
        failure!.ToString().Should().NotContain(SecretKey);
    }
}
