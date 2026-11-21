using System.Net;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;
using Microsoft.Extensions.Time.Testing;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>
/// Charging a saved card without the payer present, against an in-process stand-in for the Stripe API: the request
/// Stripe is sent, the idempotency key, the typed outcomes for a declined card and for a card that needs the payer to
/// authenticate, the check of imported ids, and that a charge is reported as taken only with its amount, currency and
/// its own id.
/// </summary>
public sealed class StripeStoredChargeTests
{
    /// <summary>The page the payer returns to after authenticating.</summary>
    private const string ReturnUrl = "https://portal.example.com/pay/return";

    /// <summary>The gateway and its stand-in API.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>Gets the stand-in for the Stripe API.</summary>
    private StubStripeHandler Stripe => _harness.Stripe;

    /// <summary>Builds the instruction of a charge in dollars.</summary>
    /// <param name="amountMinor">The amount in minor units.</param>
    /// <param name="currency">The ISO 4217 numeric currency.</param>
    /// <param name="returnUrl">The return address, or null for none.</param>
    /// <param name="key">The host's idempotency key.</param>
    /// <returns>The instruction.</returns>
    private static StoredChargeInstruction Instruction(
        long amountMinor = 1001,
        string currency = "840",
        string? returnUrl = ReturnUrl,
        string key = StripeSamples.ChargeKey)
    {
        return new StoredChargeInstruction(
            StripeSamples.CustomerId, StripeSamples.MethodId, amountMinor, currency, "INV-7", key, returnUrl);
    }

    /// <summary>
    /// Queues the answers to a first charge of a key: the lookup of the key that finds nothing, the check of the saved
    /// card and the charge.
    /// </summary>
    /// <param name="status">The status of the answer to the charge.</param>
    /// <param name="body">The body of the answer to the charge.</param>
    private void QueueCharge(HttpStatusCode status, string body)
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.Enqueue(status, body);
    }

    /// <summary>
    /// Queues the list page of a customer who has older intents behind it, none of the newest carrying the key, so the
    /// lookup goes on to the search.
    /// </summary>
    private void QueueNewestIntentsWithOlderOnesBehind()
    {
        Stripe.Enqueue(
            StripeSamples.List(true, StripeSamples.Intent("canceled", key: "attempt-other", id: "pi_Page1")));
    }

    /// <summary>
    /// A charge that went through reports the transaction, the amount and the currency Stripe states.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ATakenCharge_ReportsTheTransactionAmountAndCurrency()
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 1001));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Should().Be(
            new StoredChargeResult(StoredChargeOutcome.Succeeded, StripeSamples.IntentId, 1001, "840", null));
    }

    /// <summary>
    /// The key is looked up first, then the card is checked, and the charge is one confirmed off session call with the
    /// key derived from the host's key.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_LooksTheKeyUpThenChecksTheCardThenChargesOffSession()
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 1001));

        await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        Stripe.Requests.Should().HaveCount(3);
        Stripe.Requests[0].Method.Should().Be(HttpMethod.Get);
        Stripe.Requests[0].Path.Should().Be("/v1/payment_intents?customer=cus_Test1&limit=100");
        Stripe.Requests[1].Path.Should().Be("/v1/payment_methods/pm_Test1");
        var charge = Stripe.Requests[2];
        charge.Method.Should().Be(HttpMethod.Post);
        charge.Path.Should().Be("/v1/payment_intents");
        charge.IdempotencyKey.Should().Be("storedcharge-attempt-0001");
        charge.Body.Should().Contain("amount=1001").And.Contain("confirm=true").And.Contain("off_session=true");
        charge.Body.Should().Contain("metadata%5BhostChargeKey%5D=attempt-0001")
            .And.Contain("description=Invoice+INV-7");
    }

    /// <summary>A repeat of one attempt sends the same Stripe key and a new attempt sends another.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ARepeatSendsTheSameKeyAndANewAttemptAnotherOne()
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 1001));
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 1001));
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 1001, key: "attempt-0002"));
        var gateway = _harness.Create();
        await gateway.ChargeAsync(Instruction(), CancellationToken.None);
        await gateway.ChargeAsync(Instruction(), CancellationToken.None);
        await gateway.ChargeAsync(Instruction(key: "attempt-0002"), CancellationToken.None);

        var keys = Stripe.Requests
            .Where(request => request.Method == HttpMethod.Post)
            .Select(request => request.IdempotencyKey)
            .ToList();
        keys[0].Should().Be(keys[1]);
        keys[2].Should().NotBe(keys[0]);
    }

    /// <summary>
    /// A currency Stripe prices in hundredths is sent and read in Stripe's units and reported in the host's.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ACurrencyWithAnOddUnit_IsConvertedBothWays()
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 50000, currency: "isk"));

        var result = await _harness.Create(new Dictionary<string, string?> { ["integration:stripe:currency"] = "ISK" })
            .ChargeAsync(Instruction(500, "352"), CancellationToken.None);

        Stripe.Requests[2].Body.Should().Contain("amount=50000").And.Contain("currency=isk");
        result.AmountMinor.Should().Be(500);
        result.Currency.Should().Be("352");
    }

    /// <summary>A card the issuer declined is a declined outcome, not an exception, and nothing is retried.</summary>
    /// <param name="code">The error code Stripe gives.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("card_declined")]
    [InlineData("expired_card")]
    [InlineData("insufficient_funds")]
    [InlineData("payment_method_provider_decline")]
    [InlineData("payment_method_restricted")]
    public async Task ChargeAsync_ADeclinedCard_IsADeclinedOutcome(string code)
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError(code));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Declined);
        result.TransactionId.Should().BeNull();
        Stripe.Requests.Should().HaveCount(3);
        _harness.Log.Messages.Should().NotContain(
            message => message.Contains(StripeSamples.VendorMessage, StringComparison.Ordinal));
    }

    /// <summary>A card declined with a decline code Stripe documents as final is a declined outcome.</summary>
    /// <param name="declineCode">The decline code Stripe gives.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("insufficient_funds")]
    [InlineData("do_not_honor")]
    [InlineData("stolen_card")]
    [InlineData("generic_decline")]
    [InlineData("incorrect_address")]
    public async Task ChargeAsync_ACardDeclinedWithAFinalDeclineCode_IsADeclinedOutcome(string declineCode)
    {
        QueueCharge(
            HttpStatusCode.PaymentRequired, StripeSamples.CardError("card_declined", declineCode: declineCode));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Declined);
    }

    /// <summary>
    /// A failure Stripe documents as passing is pending, never declined, and the charge is not posted again.
    /// </summary>
    /// <param name="code">The error code Stripe gives.</param>
    /// <param name="declineCode">The decline code Stripe gives, or null for none.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("processing_error", null)]
    [InlineData("try_again_later", null)]
    [InlineData("issuer_not_available", null)]
    [InlineData("rate_limit", null)]
    [InlineData("lock_timeout", null)]
    [InlineData("api_error", null)]
    [InlineData("payment_method_not_available", null)]
    [InlineData("card_declined", "reenter_transaction")]
    [InlineData("card_declined", "issuer_not_available")]
    public async Task ChargeAsync_AFailureThatCanPass_IsPendingNotDeclined(string code, string? declineCode)
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError(code, declineCode: declineCode));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Should().Be(new StoredChargeResult(StoredChargeOutcome.Pending, null, null, null, null));
        Stripe.Requests.Count(request => request.Method == HttpMethod.Post).Should().Be(1);
    }

    /// <summary>
    /// A refusal with a code outside the documented tables, a decline code outside them or no code at all is raised,
    /// never answered as declined, because it is unknown whether the charge was refused.
    /// </summary>
    /// <param name="code">The error code Stripe gives.</param>
    /// <param name="declineCode">The decline code Stripe gives, or null for none.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("a_code_added_after_this_was_written", null)]
    [InlineData("card_declined", "a_decline_code_added_later")]
    [InlineData("payment_method_provider_timeout", null)]
    public async Task ChargeAsync_ARefusalNobodyDocumented_IsRaisedNotDeclined(string code, string? declineCode)
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError(code, declineCode: declineCode));

        var act = () => _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;
        thrown.Kind.Should().Be(StripeFailureKind.UnrecognizedRefusal);
        thrown.Message.Should().NotContain(StripeSamples.VendorMessage);
    }

    /// <summary>A refusal that states no code is raised, never answered as declined.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ARefusalWithoutACode_IsRaisedNotDeclined()
    {
        var intent = StripeSamples.Intent("requires_payment_method");
        QueueCharge(
            HttpStatusCode.PaymentRequired,
            "{\"error\":{\"type\":\"card_error\",\"payment_intent\":" + intent + "}}");

        var act = () => _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind
            .Should().Be(StripeFailureKind.UnrecognizedRefusal);
    }

    /// <summary>
    /// An authentication the issuer asks for, as an error code or as the decline code of a declined card, is sent
    /// through Stripe's page.
    /// </summary>
    /// <param name="code">The error code Stripe gives.</param>
    /// <param name="declineCode">The decline code Stripe gives, or null for none.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("authentication_not_handled", null)]
    [InlineData("card_declined", "authentication_required")]
    [InlineData("card_declined", "authentication_not_handled")]
    public async Task ChargeAsync_AnAuthenticationCode_IsActionRequiredWithStripesPage(string code, string? declineCode)
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError(code, declineCode: declineCode));
        Stripe.Enqueue(StripeSamples.Intent("requires_action", redirectUrl: StripeSamples.AuthenticationUrl));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Should().Be(
            new StoredChargeResult(
                StoredChargeOutcome.ActionRequired, null, null, null, StripeSamples.AuthenticationUrl));
    }

    /// <summary>
    /// A key that arrives again after Stripe has forgotten its Idempotency-Key finds its intent by the host key kept
    /// in the metadata, so no second intent is created and the payer is not charged twice.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_TheSameKeyAfterTheIdempotencyWindow_AnswersTheFirstChargeWithoutAnother()
    {
        var clock = new FakeTimeProvider();
        var gateway = _harness.Create(clock: clock);
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 1001));
        var first = await gateway.ChargeAsync(Instruction(), CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(25));
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Intent("succeeded", received: 1001)));

        var again = await gateway.ChargeAsync(Instruction(), CancellationToken.None);

        again.Should().Be(first);
        Stripe.Requests.Count(request => request.Method == HttpMethod.Post).Should().Be(1);
    }

    /// <summary>
    /// A customer with more intents than a list holds can be retried: the key is found by the search, so the intent
    /// that already carries it is answered and no second one is created.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ForACustomerWithALongHistory_AnswersTheEarlierChargeFoundBySearch()
    {
        QueueNewestIntentsWithOlderOnesBehind();
        Stripe.Enqueue(StripeSamples.SearchResult(false, StripeSamples.Intent("succeeded", received: 1001)));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Should().Be(
            new StoredChargeResult(StoredChargeOutcome.Succeeded, StripeSamples.IntentId, 1001, "840", null));
        Stripe.Requests.Should().HaveCount(2);
        Stripe.Requests.Should().NotContain(request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// A customer with a long history is charged once when neither the list nor the search holds the key: the card is
    /// checked and the intent is created.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ForACustomerWithALongHistory_ChargesWhenTheSearchFindsNothing()
    {
        QueueNewestIntentsWithOlderOnesBehind();
        Stripe.Enqueue(StripeSamples.SearchResult(false));
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.Enqueue(StripeSamples.Intent("succeeded", received: 1001));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Succeeded);
        Stripe.Requests.Should().HaveCount(4);
        Stripe.Requests[1].Path.Should().StartWith("/v1/payment_intents/search?query=");
        Stripe.Requests[3].Method.Should().Be(HttpMethod.Post);
        Stripe.Requests[3].Path.Should().Be("/v1/payment_intents");
    }

    /// <summary>
    /// A charge whose answer is lost to a timeout on the clock is found by its key afterwards, and a retry of the same
    /// attempt answers that charge without creating a second intent.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_AfterATimeout_TheKeyFindsTheFirstChargeAndARetryAnswersItWithoutAnother()
    {
        var clock = new FakeTimeProvider();
        var gateway = _harness.Create(clock: clock);
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.EnqueueHang();
        var lost = gateway.ChargeAsync(Instruction(), CancellationToken.None);
        Stripe.Requests.Should().HaveCount(3, "the charge is waiting for Stripe when the clock moves");
        clock.Advance(TimeSpan.FromSeconds(31));

        var timeout = () => lost;
        (await timeout.Should().ThrowAsync<StripeApiException>()).Which.Kind.Should().Be(StripeFailureKind.Timeout);
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Intent("succeeded", received: 1001)));
        var lookup = await gateway.FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Intent("succeeded", received: 1001)));
        var retry = await gateway.ChargeAsync(Instruction(), CancellationToken.None);

        lookup.Should().Be(
            new StoredChargeLookup(true, StoredChargeOutcome.Succeeded, StripeSamples.IntentId, 1001, "840", null));
        retry.Should().Be(
            new StoredChargeResult(StoredChargeOutcome.Succeeded, StripeSamples.IntentId, 1001, "840", null));
        Stripe.Requests.Count(request => request.Method == HttpMethod.Post).Should().Be(1);
    }

    /// <summary>
    /// A key Stripe has seen with other parameters, or is still working on, is raised and never answered as a charge.
    /// </summary>
    /// <param name="status">The failure status.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task ChargeAsync_AnIdempotencyConflict_IsRaisedAndNeverSucceeds(HttpStatusCode status)
    {
        QueueCharge(
            status,
            "{\"error\":{\"type\":\"idempotency_error\",\"message\":\"" + StripeSamples.VendorMessage + "\"}}");

        var act = () => _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;
        thrown.Kind.Should().Be(StripeFailureKind.HttpStatus);
        thrown.ErrorType.Should().Be("idempotency_error");
        thrown.HttpStatus.Should().Be((int)status);
        thrown.Message.Should().NotContain(StripeSamples.VendorMessage);
    }

    /// <summary>
    /// A card that needs the payer to authenticate is confirmed again with the payer present, which names the page.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ACardNeedingAuthentication_IsActionRequiredWithStripesPage()
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError("authentication_required"));
        Stripe.Enqueue(StripeSamples.Intent("requires_action", redirectUrl: StripeSamples.AuthenticationUrl));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Should().Be(
            new StoredChargeResult(
                StoredChargeOutcome.ActionRequired, null, null, null, StripeSamples.AuthenticationUrl));
        var confirm = Stripe.Requests[3];
        confirm.Path.Should().Be("/v1/payment_intents/pi_Test1/confirm");
        confirm.IdempotencyKey.Should().Be("authenticate-attempt-0001");
        confirm.Body.Should().Contain("payment_method=pm_Test1")
            .And.Contain("return_url=https%3A%2F%2Fportal.example.com%2Fpay%2Freturn");
    }

    /// <summary>
    /// Authentication needed with no return address to send the payer back to is declined, with no second call.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_AuthenticationWithoutAReturnAddress_IsDeclined()
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError("authentication_required"));

        var result = await _harness.Create().ChargeAsync(Instruction(returnUrl: null), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Declined);
        Stripe.Requests.Should().HaveCount(3);
    }

    /// <summary>
    /// An authentication page that is not https, or no page at all, is held as pending with a warning.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_AuthenticationWithoutAnHttpsPage_IsHeldAsPending()
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError("authentication_required"));
        Stripe.Enqueue(StripeSamples.Intent("requires_action", redirectUrl: "http://hooks.stripe.com/x"));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Pending);
        _harness.Log.Messages.Should().Contain(
            message => message.Contains("held as pending", StringComparison.Ordinal));
    }

    /// <summary>A charge Stripe has accepted but not settled is pending and carries no transaction.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_AProcessingCharge_IsPending()
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("processing"));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Should().Be(new StoredChargeResult(StoredChargeOutcome.Pending, null, null, null, null));
    }

    /// <summary>
    /// A charge Stripe calls succeeded is taken only with a positive amount and a currency the plugin offers.
    /// </summary>
    /// <param name="received">The amount received, or null.</param>
    /// <param name="currency">The currency, or null.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(null, "usd")]
    [InlineData(0L, "usd")]
    [InlineData(-5L, "usd")]
    [InlineData(1001L, null)]
    [InlineData(1001L, "xxx")]
    public async Task ChargeAsync_SucceededWithoutAUsableAmountOrCurrency_IsHeldAsPending(
        long? received, string? currency)
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: received, currency: currency));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Pending);
        result.TransactionId.Should().BeNull();
        _harness.Log.Messages.Should().Contain(
            message => message.Contains("held as pending", StringComparison.Ordinal));
    }

    /// <summary>
    /// An intent that was cancelled, or one that awaits a method with no reason, never reads as paid.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ACancelledIntentIsDeclinedAndOneWithoutAReasonIsPending()
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("canceled"));
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("requires_payment_method", key: "attempt-2"));
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("mystery", key: "attempt-3"));
        var gateway = _harness.Create();

        var cancelled = await gateway.ChargeAsync(Instruction(), CancellationToken.None);
        var noReason = await gateway.ChargeAsync(Instruction(key: "attempt-2"), CancellationToken.None);
        var unknown = await gateway.ChargeAsync(Instruction(key: "attempt-3"), CancellationToken.None);

        cancelled.Outcome.Should().Be(StoredChargeOutcome.Declined);
        noReason.Outcome.Should().Be(StoredChargeOutcome.Pending);
        unknown.Outcome.Should().Be(StoredChargeOutcome.Pending);
    }

    /// <summary>An answer that is for another customer, or carries another key, is never believed.</summary>
    /// <param name="customer">The customer on the answer.</param>
    /// <param name="key">The host key on the answer.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(StripeSamples.OtherCustomerId, StripeSamples.ChargeKey)]
    [InlineData(StripeSamples.CustomerId, "attempt-other")]
    [InlineData(StripeSamples.CustomerId, null)]
    public async Task ChargeAsync_AnAnswerForAnotherCharge_IsAnInvalidResponse(string customer, string? key)
    {
        QueueCharge(HttpStatusCode.OK, StripeSamples.Intent("succeeded", received: 1001, customer: customer, key: key));

        var act = () => _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind.Should().Be(StripeFailureKind.InvalidResponse);
    }

    /// <summary>
    /// A transient failure is raised, never answered as declined, because it is unknown whether money moved.
    /// </summary>
    /// <param name="status">The failure status.</param>
    /// <param name="kindName">
    /// The name of the kind it must be raised as; a name, because the enum is internal and a public test method cannot
    /// take it.
    /// </param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, nameof(StripeFailureKind.RateLimited))]
    [InlineData(HttpStatusCode.InternalServerError, nameof(StripeFailureKind.ServerError))]
    [InlineData(HttpStatusCode.BadGateway, nameof(StripeFailureKind.ServerError))]
    public async Task ChargeAsync_ATransientFailure_IsRaisedWithItsKind(HttpStatusCode status, string kindName)
    {
        QueueCharge(status, "{}");

        var act = () => _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind
            .Should().Be(Enum.Parse<StripeFailureKind>(kindName));
    }

    /// <summary>A broken connection while charging is raised as the plugin's own exception without its cause.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ABrokenConnection_IsRaisedWithoutItsCause()
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.EnqueueFailure(new HttpRequestException("connect failed to https://api.stripe.com"));

        var act = () => _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;
        thrown.Kind.Should().Be(StripeFailureKind.Transport);
        thrown.Message.Should().NotContain("connect failed");
        thrown.InnerException.Should().BeNull();
    }

    /// <summary>An imported card that is attached to another customer is declined and never charged.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_AnImportedCardOfAnotherCustomer_IsDeclinedAndNeverCharged()
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method(customer: StripeSamples.OtherCustomerId));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Declined);
        Stripe.Requests.Should().NotContain(request => request.Method == HttpMethod.Post);
    }

    /// <summary>An imported card that is detached, unknown or not a card is declined and never charged.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_AnImportedCardThatIsDetachedUnknownOrNotACard_IsDeclined()
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method(customer: null));
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(
            HttpStatusCode.NotFound, """{"error":{"type":"invalid_request_error","code":"resource_missing"}}""");
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method(type: "sepa_debit"));
        var gateway = _harness.Create();

        var detached = await gateway.ChargeAsync(Instruction(), CancellationToken.None);
        var unknown = await gateway.ChargeAsync(Instruction(), CancellationToken.None);
        var notCard = await gateway.ChargeAsync(Instruction(), CancellationToken.None);

        new[] { detached, unknown, notCard }.Should().OnlyContain(
            result => result.Outcome == StoredChargeOutcome.Declined);
        Stripe.Requests.Should().NotContain(request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// A card removed after an earlier call with the same key charged it still answers that charge, so a repeat after
    /// the removal does not turn a taken payment into a decline.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ARepeatAfterTheCardWasRemoved_AnswersTheEarlierCharge()
    {
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Intent("succeeded", received: 1001)));

        var result = await _harness.Create().ChargeAsync(Instruction(), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Succeeded);
        result.TransactionId.Should().Be(StripeSamples.IntentId);
        Stripe.Requests.Should().ContainSingle();
    }

    /// <summary>An instruction that cannot be sent is refused before any request is made.</summary>
    /// <param name="customer">The customer reference.</param>
    /// <param name="method">The method reference.</param>
    /// <param name="amount">The amount in minor units.</param>
    /// <param name="currency">The numeric currency.</param>
    /// <param name="key">The idempotency key.</param>
    /// <param name="returnUrl">The return address.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("cus_a/b", StripeSamples.MethodId, 1001L, "840", StripeSamples.ChargeKey, ReturnUrl)]
    [InlineData(StripeSamples.CustomerId, "pm_a b", 1001L, "840", StripeSamples.ChargeKey, ReturnUrl)]
    [InlineData(StripeSamples.CustomerId, "cus_Test1", 1001L, "840", StripeSamples.ChargeKey, ReturnUrl)]
    [InlineData(StripeSamples.CustomerId, StripeSamples.MethodId, 1001L, "840", "a key with spaces", ReturnUrl)]
    [InlineData(StripeSamples.CustomerId, StripeSamples.MethodId, 1001L, "840", "", ReturnUrl)]
    [InlineData(StripeSamples.CustomerId, StripeSamples.MethodId, 1001L, "978", StripeSamples.ChargeKey, ReturnUrl)]
    [InlineData(StripeSamples.CustomerId, StripeSamples.MethodId, 1001L, "999", StripeSamples.ChargeKey, ReturnUrl)]
    [InlineData(
        StripeSamples.CustomerId,
        StripeSamples.MethodId,
        1001L,
        "840",
        StripeSamples.ChargeKey,
        "http://portal.example.com/x")]
    [InlineData(StripeSamples.CustomerId, StripeSamples.MethodId, 1001L, "840", StripeSamples.ChargeKey, "/relative")]
    public async Task ChargeAsync_RefusesAnInstructionThatCannotBeSent(
        string customer, string method, long amount, string currency, string key, string returnUrl)
    {
        var instruction = new StoredChargeInstruction(customer, method, amount, currency, "INV-7", key, returnUrl);

        var act = () => _harness.Create().ChargeAsync(instruction, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A charge for nothing, for a negative amount, or without an invoice reference is refused.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_RefusesAnAmountThatIsNotPositiveAndABlankInvoiceReference()
    {
        var gateway = _harness.Create();

        var zero = () => gateway.ChargeAsync(Instruction(0), CancellationToken.None);
        var negative = () => gateway.ChargeAsync(Instruction(-1), CancellationToken.None);
        var blank = () => gateway.ChargeAsync(Instruction() with { InvoiceReference = " " }, CancellationToken.None);

        await zero.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await negative.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await blank.Should().ThrowAsync<ArgumentException>();
        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>An amount a three-decimal currency cannot carry is refused, never rounded.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_AnAmountTheCurrencyCannotCarry_IsRefusedNotRounded()
    {
        var gateway = _harness.Create(new Dictionary<string, string?> { ["integration:stripe:currency"] = "KWD" });

        var act = () => gateway.ChargeAsync(Instruction(1005, "414"), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>An unconfigured gateway raises instead of sending anything.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_WithoutASecretKey_Raises()
    {
        var gateway = _harness.Create(new Dictionary<string, string?> { ["integration:stripe:secret_key"] = null });

        var act = () => gateway.ChargeAsync(Instruction(), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>
    /// The secret key, the vendor's sentence and a refused card never reach a log line or an exception message.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_NeverLogsTheSecretKeyOrTheVendorSentence()
    {
        QueueCharge(HttpStatusCode.PaymentRequired, StripeSamples.CardError());
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.Enqueue(
            HttpStatusCode.BadRequest,
            """{"error":{"type":"api_error","message":"VENDOR-MESSAGE-MARKER sk_test_UNIQUE_MARKER_123"}}""");
        var gateway = _harness.Create();

        await gateway.ChargeAsync(Instruction(), CancellationToken.None);
        var act = () => gateway.ChargeAsync(Instruction(key: "attempt-2"), CancellationToken.None);
        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;

        thrown.Message.Should().NotContain(StripeSamples.VendorMessage).And.NotContain(StripeGatewayHarness.SecretKey);
        _harness.Log.Messages.Should().NotContain(message =>
            message.Contains(StripeGatewayHarness.SecretKey, StringComparison.Ordinal)
            || message.Contains(StripeSamples.VendorMessage, StringComparison.Ordinal));
    }

    /// <summary>A key that never charged is not found, after the customer's intents were read to their end.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AKeyThatNeverCharged_IsNotFound()
    {
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Intent("succeeded", received: 1, key: "attempt-other")));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Should().Be(new StoredChargeLookup(false, null, null, null, null, null));
        Stripe.Requests.Single().Path.Should().Be("/v1/payment_intents?customer=cus_Test1&limit=100");
    }

    /// <summary>A key that charged is found with how the charge stands now.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_ATakenCharge_IsFoundWithTheTransactionAmountAndCurrency()
    {
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Intent("succeeded", received: 1001)));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Should().Be(
            new StoredChargeLookup(true, StoredChargeOutcome.Succeeded, StripeSamples.IntentId, 1001, "840", null));
    }

    /// <summary>
    /// A charge older than the customer's newest intents is found by one search on the customer and the key, however
    /// long the history is.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AChargeOlderThanTheNewestIntents_IsFoundBySearch()
    {
        QueueNewestIntentsWithOlderOnesBehind();
        Stripe.Enqueue(StripeSamples.SearchResult(false, StripeSamples.Intent("succeeded", received: 1001)));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Should().Be(
            new StoredChargeLookup(true, StoredChargeOutcome.Succeeded, StripeSamples.IntentId, 1001, "840", null));
        Stripe.Requests.Should().HaveCount(2);
        Stripe.Requests[1].Path.Should().StartWith("/v1/payment_intents/search?query=");
    }

    /// <summary>
    /// A charge among the newest intents is found by the list alone, because a search lags behind writes and a charge
    /// made a moment ago must not depend on it.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AChargeAmongTheNewestIntents_IsFoundWithoutASearch()
    {
        Stripe.Enqueue(StripeSamples.List(true, StripeSamples.Intent("succeeded", received: 1001)));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Found.Should().BeTrue();
        Stripe.Requests.Should().ContainSingle();
    }

    /// <summary>A key that neither the newest intents nor the search holds is not found.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AKeyThatNeitherTheListNorTheSearchHolds_IsNotFound()
    {
        QueueNewestIntentsWithOlderOnesBehind();
        Stripe.Enqueue(StripeSamples.SearchResult(false));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Should().Be(new StoredChargeLookup(false, null, null, null, null, null));
        Stripe.Requests.Should().HaveCount(2);
    }

    /// <summary>A search ignores case, so a hit with a key that differs in case only is not the key.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_ASearchHitThatDiffersInCaseOnly_IsNotTheKey()
    {
        QueueNewestIntentsWithOlderOnesBehind();
        Stripe.Enqueue(
            StripeSamples.SearchResult(false, StripeSamples.Intent("succeeded", received: 1, key: "ATTEMPT-0001")));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Found.Should().BeFalse();
    }

    /// <summary>
    /// A search that holds more matches than it returned cannot show that the key is absent, so the lookup raises
    /// instead of answering not found.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_ASearchWithMoreMatchesThanItReturned_Raises()
    {
        QueueNewestIntentsWithOlderOnesBehind();
        Stripe.Enqueue(
            StripeSamples.SearchResult(true, StripeSamples.Intent("succeeded", received: 1, key: "ATTEMPT-0001")));

        var act = () => _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind
            .Should().Be(StripeFailureKind.LookupIncomplete);
    }

    /// <summary>
    /// A key with a quote or a backslash cannot be put into a search query, so when the customer has older intents the
    /// lookup raises instead of answering not found, and no search is made.
    /// </summary>
    /// <param name="key">A key that cannot be searched.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("a'b")]
    [InlineData("a\"b")]
    [InlineData("a\\b")]
    public async Task FindChargeAsync_AKeyThatCannotBeSearched_RaisesWhenThereAreOlderIntents(string key)
    {
        QueueNewestIntentsWithOlderOnesBehind();

        var act = () => _harness.Create().FindChargeAsync(StripeSamples.CustomerId, key, CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind
            .Should().Be(StripeFailureKind.LookupIncomplete);
        Stripe.Requests.Should().ContainSingle();
    }

    /// <summary>A key that cannot be searched is still found among the newest intents, which need no search.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AKeyThatCannotBeSearched_IsStillFoundAmongTheNewestIntents()
    {
        Stripe.Enqueue(StripeSamples.List(true, StripeSamples.Intent("succeeded", received: 1001, key: "a'b")));

        var lookup = await _harness.Create().FindChargeAsync(StripeSamples.CustomerId, "a'b", CancellationToken.None);

        lookup.Found.Should().BeTrue();
    }

    /// <summary>
    /// A search Stripe refuses, for example where it is not offered, is raised and never answered as not found.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AFailureOfTheSearch_IsRaisedAndNeverNotFound()
    {
        QueueNewestIntentsWithOlderOnesBehind();
        Stripe.Enqueue(HttpStatusCode.BadRequest, """{"error":{"type":"invalid_request_error"}}""");

        var act = () => _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind.Should().Be(StripeFailureKind.HttpStatus);
    }

    /// <summary>A failure while looking is raised, never answered as not found.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AFailureOfStripe_IsRaisedAndNeverNotFound()
    {
        Stripe.Enqueue(HttpStatusCode.ServiceUnavailable, "{}");

        var act = () => _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind.Should().Be(StripeFailureKind.ServerError);
    }

    /// <summary>
    /// A charge that waits for the payer is found with the page, and without it before the page is opened.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AChargeWaitingForThePayer_IsActionRequired()
    {
        Stripe.Enqueue(
            StripeSamples.List(
                false, StripeSamples.Intent("requires_action", redirectUrl: StripeSamples.AuthenticationUrl)));
        Stripe.Enqueue(
            StripeSamples.List(
                false, StripeSamples.Intent("requires_payment_method", errorCode: "authentication_required")));
        var gateway = _harness.Create();

        var withPage = await gateway.FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);
        var withoutPage = await gateway.FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        withPage.Should().Be(
            new StoredChargeLookup(
                true, StoredChargeOutcome.ActionRequired, null, null, null, StripeSamples.AuthenticationUrl));
        withoutPage.Should().Be(
            new StoredChargeLookup(true, StoredChargeOutcome.ActionRequired, null, null, null, null));
    }

    /// <summary>A charge the payer failed to authenticate, or the issuer declined, is found as declined.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_ARefusedCharge_IsDeclined()
    {
        Stripe.Enqueue(
            StripeSamples.List(
                false,
                StripeSamples.Intent("requires_payment_method", errorCode: "payment_intent_authentication_failure")));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Should().Be(new StoredChargeLookup(true, StoredChargeOutcome.Declined, null, null, null, null));
    }

    /// <summary>An intent that carries the key but belongs to another customer is not believed.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_AnIntentOfAnotherCustomer_IsAnInvalidResponse()
    {
        Stripe.Enqueue(
            StripeSamples.List(
                false, StripeSamples.Intent("succeeded", received: 1001, customer: StripeSamples.OtherCustomerId)));

        var act = () => _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>A customer or key of the wrong shape is refused before any request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_RefusesAnUnusableCustomerOrKey()
    {
        var gateway = _harness.Create();

        var customer = () => gateway.FindChargeAsync("pm_Test1", StripeSamples.ChargeKey, CancellationToken.None);
        var key = () => gateway.FindChargeAsync(StripeSamples.CustomerId, "a key", CancellationToken.None);

        await customer.Should().ThrowAsync<ArgumentException>();
        await key.Should().ThrowAsync<ArgumentException>();
        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>
    /// A SEPA bank account is charged in euro, restricted to its own type, and the debit that is still processing is
    /// a pending outcome, never a paid one.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ChargeAsync_ASepaBankAccountInEuro_IsPendingWhileTheDebitProcesses()
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method(type: "sepa_debit", last4: "3000"));
        Stripe.Enqueue(StripeSamples.Intent("processing", currency: "eur"));
        var gateway = _harness.Create(new Dictionary<string, string?> { ["integration:stripe:currency"] = "EUR" });

        var result = await gateway.ChargeAsync(Instruction(currency: "978"), CancellationToken.None);

        result.Should().Be(new StoredChargeResult(StoredChargeOutcome.Pending, null, null, null, null));
        Stripe.Requests[2].Body.Should().Contain("payment_method_types%5B0%5D=sepa_debit")
            .And.Contain("currency=eur")
            .And.Contain("confirm=true")
            .And.Contain("off_session=true");
    }

    /// <summary>When the bank debit settles, the lookup of the same key reports it as taken with its amount.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task FindChargeAsync_ASettledBankDebit_IsSucceeded()
    {
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Intent("succeeded", received: 1001, currency: "eur")));

        var lookup = await _harness.Create().FindChargeAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        lookup.Should().Be(
            new StoredChargeLookup(true, StoredChargeOutcome.Succeeded, StripeSamples.IntentId, 1001, "978", null));
    }

    /// <summary>
    /// A SEPA bank account is not charged in another currency, and a bank account of another type is never charged:
    /// the charge is declined and nothing is posted.
    /// </summary>
    /// <param name="type">Stripe's type of the saved method.</param>
    /// <param name="currency">The currency of the instance.</param>
    /// <param name="numeric">The ISO 4217 numeric code of that currency.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("sepa_debit", "USD", "840")]
    [InlineData("bacs_debit", "GBP", "826")]
    [InlineData("us_bank_account", "USD", "840")]
    public async Task ChargeAsync_AMethodThatCannotBeChargedInTheCurrency_IsDeclinedWithoutAPost(
        string type, string currency, string numeric)
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Method(type: type));
        var gateway = _harness.Create(new Dictionary<string, string?> { ["integration:stripe:currency"] = currency });

        var result = await gateway.ChargeAsync(Instruction(currency: numeric), CancellationToken.None);

        result.Outcome.Should().Be(StoredChargeOutcome.Declined);
        Stripe.Requests.Should().NotContain(request => request.Method == HttpMethod.Post);
    }
}
