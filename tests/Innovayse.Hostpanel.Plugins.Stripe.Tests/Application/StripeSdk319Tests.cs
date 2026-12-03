using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>
/// What Hostpanel.Sdk 3.19.0 adds to a payment plugin: a charge in the invoice currency, a payment taken back by a lost
/// dispute, the reason a payment failed, and a refund that finishes after the call that starts it.
/// </summary>
public sealed class StripeSdk319Tests
{
    /// <summary>A paid session whose payment intent, expanded, shows a dispute with the given status.</summary>
    private const string DisputedSession =
        """{"id":"cs_test_1","status":"complete","payment_status":"paid","payment_intent":{"id":"pi_1","latest_charge":{"id":"ch_1","dispute":{"id":"dp_1","status":"STATUS"}}},"amount_total":1001,"currency":"usd"}""";

    /// <summary>The harness that wires a gateway to the stand-in Stripe API.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>Builds an instruction to refund 500 of the session paid in test.</summary>
    /// <returns>The instruction.</returns>
    private static RefundInstruction Refund()
    {
        return new RefundInstruction("cs_test_1", 500, "refund-1", 0);
    }

    /// <summary>With the setting off the gateway takes only the configured currency, as before.</summary>
    [Fact]
    public void AcceptsCurrency_WithOneCurrencyPerInstance_TakesOnlyTheConfiguredOne()
    {
        var gateway = (IPaymentPlugin)_harness.Create();

        gateway.AcceptsCurrency("840").Should().BeTrue();
        gateway.AcceptsCurrency("978").Should().BeFalse();
    }

    /// <summary>With the setting on the gateway takes every currency it offers and nothing else.</summary>
    [Fact]
    public void AcceptsCurrency_WithMultiCurrency_TakesEveryOfferedCurrency()
    {
        var gateway = (IPaymentPlugin)_harness.Create(new() { ["integration:stripe:multi_currency"] = "true" });

        gateway.AcceptsCurrency("978").Should().BeTrue();
        gateway.AcceptsCurrency("826").Should().BeTrue();
        gateway.AcceptsCurrency("999").Should().BeFalse();
    }

    /// <summary>A payment is charged in the currency of its invoice, in that currency's units.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithMultiCurrency_ChargesTheInvoiceCurrencyAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        var gateway = _harness.Create(new() { ["integration:stripe:multi_currency"] = "true" });

        await gateway.CreatePaymentAsync(Instruction("392", 1500), CancellationToken.None);

        var body = Uri.UnescapeDataString(_harness.Stripe.Requests.Single().Body);
        body.Should().Contain("currency]=jpy").And.Contain("unit_amount]=1500");
    }

    /// <summary>Without the setting an invoice in another currency is refused before Stripe is called.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithOneCurrencyPerInstance_RefusesAnotherCurrencyAsync()
    {
        var act = () => _harness.Create().CreatePaymentAsync(Instruction("978", 1000), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _harness.Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A host that sends no currency is charged in the configured one, as before 3.19.0.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithoutAnInvoiceCurrency_ChargesTheConfiguredCurrencyAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);

        await _harness.Create().CreatePaymentAsync(Instruction(null, 1001), CancellationToken.None);

        Uri.UnescapeDataString(_harness.Stripe.Requests.Single().Body).Should().Contain("currency]=usd");
    }

    /// <summary>A payment whose dispute was lost is reversed, without a transaction id or amount.</summary>
    [Fact]
    public async Task GetStatusAsync_AfterALostDispute_AnswersReversedAsync()
    {
        _harness.Stripe.Enqueue(DisputedSession.Replace("STATUS", "lost"));

        var status = await _harness.Create().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Reversed);
        status.TransactionId.Should().BeNull();
        status.RawStatus.Should().Be("dispute_lost");
    }

    /// <summary>A dispute that is open or was won leaves the payment paid, since the money is not gone.</summary>
    /// <param name="disputeStatus">The status Stripe reports for the dispute.</param>
    [Theory]
    [InlineData("needs_response")]
    [InlineData("under_review")]
    [InlineData("won")]
    [InlineData("warning_closed")]
    public async Task GetStatusAsync_WhileADisputeIsNotLost_StaysPaidAsync(string disputeStatus)
    {
        _harness.Stripe.Enqueue(DisputedSession.Replace("STATUS", disputeStatus));

        var status = await _harness.Create().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Paid);
        status.TransactionId.Should().Be("pi_1");
    }

    /// <summary>The session read asks Stripe for the payment's charge and dispute in the same call.</summary>
    [Fact]
    public async Task GetStatusAsync_ExpandsTheDisputeOfTheChargeAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);

        await _harness.Create().GetStatusAsync("cs_test_1", CancellationToken.None);

        _harness.Stripe.Requests.Single().Path.Should()
            .Be("/v1/checkout/sessions/cs_test_1?expand%5B%5D=payment_intent.latest_charge.dispute");
    }

    /// <summary>A refused attempt on an open session keeps it pending and names the reason, so the payer can try again.</summary>
    /// <param name="error">The <c>last_payment_error</c> of the intent.</param>
    /// <param name="expected">The reason the host gets.</param>
    [Theory]
    [InlineData("""{"code":"card_declined","decline_code":"insufficient_funds"}""", PaymentFailureReason.InsufficientFunds)]
    [InlineData("""{"code":"card_declined","decline_code":"stolen_card"}""", PaymentFailureReason.FraudSuspected)]
    [InlineData("""{"code":"card_declined"}""", PaymentFailureReason.Declined)]
    [InlineData("""{"code":"card_declined","decline_code":"made_up"}""", PaymentFailureReason.Declined)]
    [InlineData("""{"code":"expired_card"}""", PaymentFailureReason.ExpiredPaymentMethod)]
    [InlineData("""{"code":"incorrect_cvc"}""", PaymentFailureReason.InvalidPaymentDetails)]
    [InlineData("""{"code":"authentication_failure"}""", PaymentFailureReason.AuthenticationFailed)]
    [InlineData("""{"code":"processing_error"}""", PaymentFailureReason.ProcessingError)]
    public async Task GetStatusAsync_AfterARefusedAttempt_NamesTheReasonAsync(string error, PaymentFailureReason expected)
    {
        _harness.Stripe.Enqueue(
            """{"id":"cs_test_1","status":"open","payment_status":"unpaid","payment_intent":{"id":"pi_1","last_payment_error":"""
            + error + """},"amount_total":1001,"currency":"usd"}""");

        var status = await _harness.Create().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Pending);
        status.FailureReason.Should().Be(expected);
    }

    /// <summary>A code in no table names no reason, and a session without an error names none.</summary>
    [Fact]
    public async Task GetStatusAsync_WithAnUnknownCodeOrNoError_NamesNoReasonAsync()
    {
        _harness.Stripe.Enqueue(
            """{"id":"cs_test_1","status":"open","payment_status":"unpaid","payment_intent":{"id":"pi_1","last_payment_error":{"code":"something_new"}},"currency":"usd"}""");
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        var gateway = _harness.Create();

        var unknown = await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);
        var none = await gateway.GetStatusAsync("cs_test_1", CancellationToken.None);

        unknown.FailureReason.Should().BeNull();
        none.FailureReason.Should().BeNull();
    }

    /// <summary>Text taken from Stripe's error never becomes a reason: only a plain machine code is read.</summary>
    [Fact]
    public async Task GetStatusAsync_WithAMessageInsteadOfACode_NamesNoReasonAsync()
    {
        _harness.Stripe.Enqueue(
            """{"id":"cs_test_1","status":"expired","payment_status":"unpaid","payment_intent":{"id":"pi_1","last_payment_error":{"code":"Card Declined!","message":"secret text"}},"currency":"usd"}""");

        var status = await _harness.Create().GetStatusAsync("cs_test_1", CancellationToken.None);

        status.State.Should().Be(GatewayPaymentState.Declined);
        status.FailureReason.Should().BeNull();
    }

    /// <summary>The payment intent and the currency the host kept make a refund without reading the session.</summary>
    [Fact]
    public async Task StartRefundAsync_WithTheKnownPaymentIntent_RefundsWithoutReadingTheSessionAsync()
    {
        _harness.Stripe.Enqueue("""{"id":"re_1","status":"succeeded"}""");
        var instruction = Refund() with { TransactionId = "pi_1", Currency = "840" };

        var result = await ((IPaymentRefundStatePlugin)_harness.Create()).StartRefundAsync(instruction, CancellationToken.None);

        result.State.Should().Be(PaymentRefundState.Completed);
        result.GatewayReference.Should().Be("re_1");
        var request = _harness.Stripe.Requests.Single();
        request.Path.Should().Be("/v1/refunds");
        request.Body.Should().Contain("payment_intent=pi_1").And.Contain("amount=500");
        request.IdempotencyKey.Should().NotBeNullOrEmpty();
    }

    /// <summary>A zero decimal currency is refunded in its own units, taken from the instruction.</summary>
    [Fact]
    public async Task StartRefundAsync_ConvertsWithTheInstructionCurrencyAsync()
    {
        _harness.Stripe.Enqueue("""{"id":"re_1","status":"succeeded"}""");
        var instruction = new RefundInstruction("cs_test_1", 150000, "refund-2", 0) { TransactionId = "pi_1", Currency = "352" };

        await ((IPaymentRefundStatePlugin)_harness.Create()).StartRefundAsync(instruction, CancellationToken.None);

        _harness.Stripe.Requests.Single().Body.Should().Contain("amount=1500");
    }

    /// <summary>A host without the transaction id or the currency keeps the read of the session.</summary>
    [Fact]
    public async Task StartRefundAsync_WithoutWhatTheHostKnows_ReadsTheSessionAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_1","status":"pending"}""");

        var result = await ((IPaymentRefundStatePlugin)_harness.Create()).StartRefundAsync(Refund(), CancellationToken.None);

        result.State.Should().Be(PaymentRefundState.Pending);
        _harness.Stripe.Requests.Should().HaveCount(2);
        _harness.Stripe.Requests[0].Method.Should().Be(HttpMethod.Get);
    }

    /// <summary>A transaction id that is not a payment intent is never sent to Stripe as one.</summary>
    [Fact]
    public async Task StartRefundAsync_WithATransactionIdOfTheWrongShape_ReadsTheSessionAsync()
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.PaidSession);
        _harness.Stripe.Enqueue("""{"id":"re_1","status":"succeeded"}""");
        var instruction = Refund() with { TransactionId = "cs_test_1&amount=1", Currency = "840" };

        await ((IPaymentRefundStatePlugin)_harness.Create()).StartRefundAsync(instruction, CancellationToken.None);

        _harness.Stripe.Requests.Should().HaveCount(2);
        _harness.Stripe.Requests[1].Body.Should().Contain("payment_intent=pi_1");
    }

    /// <summary>A refund that Stripe created and failed at once is a refusal, like the other overloads.</summary>
    [Fact]
    public async Task StartRefundAsync_WhenStripeFailsTheRefundAtOnce_RefusesAsync()
    {
        _harness.Stripe.Enqueue("""{"id":"re_1","status":"failed"}""");
        var instruction = Refund() with { TransactionId = "pi_1", Currency = "840" };

        var act = () => ((IPaymentRefundStatePlugin)_harness.Create()).StartRefundAsync(instruction, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>The refund state follows Stripe's status, and reading it changes nothing.</summary>
    /// <param name="status">Stripe's refund status.</param>
    /// <param name="expected">The state the host gets.</param>
    [Theory]
    [InlineData("succeeded", PaymentRefundState.Completed)]
    [InlineData("pending", PaymentRefundState.Pending)]
    [InlineData("requires_action", PaymentRefundState.Pending)]
    [InlineData("failed", PaymentRefundState.Failed)]
    [InlineData("canceled", PaymentRefundState.Failed)]
    [InlineData("something_new", PaymentRefundState.Pending)]
    public async Task GetRefundStateAsync_FollowsStripesStatusAsync(string status, PaymentRefundState expected)
    {
        _harness.Stripe.Enqueue("{\"id\":\"re_1\",\"status\":\"" + status + "\"}");

        var result = await ((IPaymentRefundStatePlugin)_harness.Create())
            .GetRefundStateAsync(Refund(), "re_1", CancellationToken.None);

        result.State.Should().Be(expected);
        result.GatewayReference.Should().Be("re_1");
        var request = _harness.Stripe.Requests.Single();
        request.Method.Should().Be(HttpMethod.Get);
        request.Path.Should().Be("/v1/refunds/re_1");
    }

    /// <summary>A reference that is not a refund id never reaches the request path.</summary>
    [Fact]
    public async Task GetRefundStateAsync_RefusesAReferenceOfTheWrongShapeAsync()
    {
        var act = () => ((IPaymentRefundStatePlugin)_harness.Create())
            .GetRefundStateAsync(Refund(), "re_1/../../account", CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _harness.Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>Builds a payment instruction in a currency.</summary>
    /// <param name="currency">The ISO 4217 numeric code, or null for a host that sends none.</param>
    /// <param name="amountMinor">The amount in minor units.</param>
    /// <returns>The instruction.</returns>
    private static PaymentInstruction Instruction(string? currency, long amountMinor)
    {
        return new PaymentInstruction("INV7-1700000000", amountMinor, "https://portal.example.com/payment/result?invoice=7", "Invoice #7", "en")
        {
            Currency = currency,
        };
    }
}
