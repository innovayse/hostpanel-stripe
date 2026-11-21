using System.Net;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Infrastructure;

/// <summary>
/// <see cref="StripeStoredClient"/> against an in-process stand-in for the Stripe API: the requests it writes, the
/// answers it reads, and that an id of the wrong shape is refused before any request is made.
/// </summary>
public sealed class StripeStoredClientTests
{
    /// <summary>The stand-in for the Stripe API.</summary>
    private readonly StubStripeHandler _stripe = new();

    /// <summary>Builds a client wired to the stand-in API.</summary>
    /// <returns>The client under test.</returns>
    private StripeStoredClient CreateClient()
    {
        return new StripeStoredClient(
            new StripeTransport(new HttpClient(_stripe), "sk_test_UNIQUE_MARKER_123", TimeProvider.System));
    }

    /// <summary>Builds the instruction of an off session charge.</summary>
    /// <returns>The instruction.</returns>
    private static StripeIntentInstruction Charge()
    {
        return new StripeIntentInstruction(
            StripeSamples.CustomerId,
            StripeSamples.MethodId,
            StripePaymentMethodType.Card,
            1001,
            "USD",
            "INV-7",
            StripeSamples.ChargeKey,
            "storedcharge-attempt-0001");
    }

    /// <summary>A search puts the checked reference into a query that is sent escaped.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SearchCustomersAsync_SendsAnEscapedQueryOnTheReference()
    {
        _stripe.Enqueue(StripeSamples.List(false, StripeSamples.Customer()));

        var found = await CreateClient().SearchCustomersAsync("client-7", CancellationToken.None);

        found.Should().ContainSingle().Which.ClientReference.Should().Be("client-7");
        var call = _stripe.Requests.Single();
        call.Method.Should().Be(HttpMethod.Get);
        call.Path.Should().StartWith("/v1/customers/search?query=").And.EndWith("&limit=10");
        Uri.UnescapeDataString(call.Path).Should().Contain("metadata['clientReference']:'client-7'");
    }

    /// <summary>A reference that could break out of the query is refused before any request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SearchCustomersAsync_RefusesAReferenceThatCouldBreakTheQuery()
    {
        var act = () => CreateClient().SearchCustomersAsync("a' OR metadata['x']:'y", CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A customer is created with the reference in its metadata and the key in the header.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreateCustomerAsync_StoresTheReferenceInMetadataAndSendsTheKey()
    {
        _stripe.Enqueue(StripeSamples.Customer());

        var created = await CreateClient().CreateCustomerAsync(
            new StripeCustomerInstruction("client-7", "a@example.com", null, "customer-client-7-abc"),
            CancellationToken.None);

        created.Id.Should().Be(StripeSamples.CustomerId);
        var call = _stripe.Requests.Single();
        call.Path.Should().Be("/v1/customers");
        call.IdempotencyKey.Should().Be("customer-client-7-abc");
        call.Body.Should().Be("metadata%5BclientReference%5D=client-7&email=a%40example.com");
    }

    /// <summary>The default method is set through the invoice settings of the customer.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SetDefaultMethodAsync_PostsTheInvoiceSettings()
    {
        _stripe.Enqueue(StripeSamples.Customer(defaultMethod: StripeSamples.MethodId));

        var customer = await CreateClient().SetDefaultMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        customer.DefaultMethodId.Should().Be(StripeSamples.MethodId);
        var call = _stripe.Requests.Single();
        call.Path.Should().Be("/v1/customers/cus_Test1");
        call.Body.Should().Be("invoice_settings%5Bdefault_payment_method%5D=pm_Test1");
    }

    /// <summary>A setup session is a Checkout Session in setup mode for the customer, for cards only.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreateSetupSessionAsync_OpensACheckoutSessionInSetupMode()
    {
        _stripe.Enqueue(
            StripeSamples.SetupSession(
                "open",
                null,
                null,
                StripeSamples.CustomerId,
                StripeSamples.SessionId,
                "https://checkout.stripe.com/c/pay/cs_test_setup1"));

        var session = await CreateClient().CreateSetupSessionAsync(
            new StripeSetupInstruction(
                StripeSamples.CustomerId, "https://portal.example.com/cards", [StripePaymentMethodType.Card], null),
            CancellationToken.None);

        session.Id.Should().Be(StripeSamples.SessionId);
        session.Status.Should().Be(StripeCheckoutStatus.Open);
        session.Url.Should().Be("https://checkout.stripe.com/c/pay/cs_test_setup1");
        var call = _stripe.Requests.Single();
        call.Path.Should().Be("/v1/checkout/sessions");
        call.Body.Should().Contain("mode=setup")
            .And.Contain("customer=cus_Test1")
            .And.Contain("payment_method_types%5B0%5D=card")
            .And.NotContain("currency");
        call.Body.Should().Contain("success_url=https%3A%2F%2Fportal.example.com%2Fcards");
    }

    /// <summary>A setup page that offers a bank debit lists every type and carries the currency Stripe needs.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreateSetupSessionAsync_WithABankDebit_ListsEveryTypeAndSendsTheCurrency()
    {
        _stripe.Enqueue(StripeSamples.SetupSession("open", null, null, url: "https://checkout.stripe.com/c/pay/x"));

        await CreateClient().CreateSetupSessionAsync(
            new StripeSetupInstruction(
                StripeSamples.CustomerId,
                "https://portal.example.com/cards",
                [StripePaymentMethodType.Card, StripePaymentMethodType.SepaDebit],
                "EUR"),
            CancellationToken.None);

        _stripe.Requests.Single().Body.Should().Contain("payment_method_types%5B0%5D=card")
            .And.Contain("payment_method_types%5B1%5D=sepa_debit")
            .And.Contain("currency=eur");
    }

    /// <summary>A setup session is read with its SetupIntent and the card it stored expanded.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetSetupSessionAsync_ExpandsTheStoredMethod()
    {
        _stripe.Enqueue(StripeSamples.SetupSession(method: StripeSamples.Method()));

        var session = await CreateClient().GetSetupSessionAsync(StripeSamples.SessionId, CancellationToken.None);

        session.SetupStatus.Should().Be(StripeIntentStatus.Succeeded);
        Assert.NotNull(session.Method);
        session.Method.Id.Should().Be(StripeSamples.MethodId);
        _stripe.Requests.Single().Path.Should().StartWith("/v1/checkout/sessions/cs_test_setup1?expand")
            .And.EndWith("setup_intent.payment_method");
    }

    /// <summary>
    /// The saved methods of a customer are listed with one call per storable type, cards and SEPA bank accounts, and
    /// the answers are joined; a bank account carries its last four digits and no expiry.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ListPaymentMethodsAsync_ListsEveryStorableTypeOfTheCustomer()
    {
        _stripe.Enqueue(StripeSamples.List(false, StripeSamples.Method()));
        _stripe.Enqueue(StripeSamples.List(false, StripeSamples.Method("pm_Test2", type: "sepa_debit", last4: "3000")));

        var methods = await CreateClient().ListPaymentMethodsAsync(StripeSamples.CustomerId, CancellationToken.None);

        methods.Should().HaveCount(2);
        methods[0].Type.Should().Be(StripePaymentMethodType.Card);
        methods[0].Last4.Should().Be("4242");
        methods[1].Type.Should().Be(StripePaymentMethodType.SepaDebit);
        methods[1].Last4.Should().Be("3000");
        methods[1].ExpiryMonth.Should().Be(0);
        methods[1].ExpiryYear.Should().Be(0);
        _stripe.Requests.Select(request => request.Path).Should().Equal(
            "/v1/payment_methods?customer=cus_Test1&type=card&limit=100",
            "/v1/payment_methods?customer=cus_Test1&type=sepa_debit&limit=100");
    }

    /// <summary>A method of a type the plugin does not know is read as such, with no card members.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetPaymentMethodAsync_AnUnknownType_IsReadAsOther()
    {
        _stripe.Enqueue(StripeSamples.Method(type: "us_bank_account"));

        var method = await CreateClient().GetPaymentMethodAsync(StripeSamples.MethodId, CancellationToken.None);

        method.Type.Should().Be(StripePaymentMethodType.Other);
        method.Last4.Should().BeNull();
    }

    /// <summary>A charge of a bank account is restricted to the account's own type.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentIntentAsync_RestrictsTheIntentToTheTypeOfTheMethod()
    {
        _stripe.Enqueue(StripeSamples.Intent("processing"));

        await CreateClient().CreatePaymentIntentAsync(
            Charge() with { MethodType = StripePaymentMethodType.SepaDebit, Currency = "EUR" },
            CancellationToken.None);

        _stripe.Requests.Single().Body.Should().Contain("payment_method_types%5B0%5D=sepa_debit")
            .And.Contain("currency=eur");
    }

    /// <summary>A card whose expiry cannot be one is an invalid response, not a card.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task GetPaymentMethodAsync_ACardWithoutAUsableExpiry_IsAnInvalidResponse()
    {
        _stripe.Enqueue(StripeSamples.Method(month: 13));

        var act = () => CreateClient().GetPaymentMethodAsync(StripeSamples.MethodId, CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.Kind.Should().Be(StripeFailureKind.InvalidResponse);
    }

    /// <summary>Detaching posts to the detach path of the method.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task DetachPaymentMethodAsync_PostsToTheDetachPath()
    {
        _stripe.Enqueue(StripeSamples.Method(customer: null));

        var method = await CreateClient().DetachPaymentMethodAsync(StripeSamples.MethodId, CancellationToken.None);

        method.CustomerId.Should().BeNull();
        var call = _stripe.Requests.Single();
        call.Method.Should().Be(HttpMethod.Post);
        call.Path.Should().Be("/v1/payment_methods/pm_Test1/detach");
    }

    /// <summary>The newest hundred intents of a customer are listed, with the flag for older ones.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ListPaymentIntentsAsync_ListsTheNewestHundredWithTheFlagForOlderOnes()
    {
        _stripe.Enqueue(StripeSamples.List(true, StripeSamples.Intent("succeeded", received: 5)));

        var page = await CreateClient().ListPaymentIntentsAsync(StripeSamples.CustomerId, CancellationToken.None);

        page.Items.Should().ContainSingle().Which.Id.Should().Be(StripeSamples.IntentId);
        page.HasMore.Should().BeTrue();
        var call = _stripe.Requests.Single();
        call.Method.Should().Be(HttpMethod.Get);
        call.Path.Should().Be("/v1/payment_intents?customer=cus_Test1&limit=100");
    }

    /// <summary>
    /// A search asks for the customer and the host key together, in a query that is sent escaped, and reads the answer
    /// like a list.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SearchPaymentIntentsAsync_SendsAnEscapedQueryOnTheCustomerAndTheKey()
    {
        _stripe.Enqueue(StripeSamples.SearchResult(false, StripeSamples.Intent("succeeded", received: 5)));

        var page = await CreateClient().SearchPaymentIntentsAsync(
            StripeSamples.CustomerId, StripeSamples.ChargeKey, CancellationToken.None);

        page.Items.Should().ContainSingle().Which.ChargeKey.Should().Be(StripeSamples.ChargeKey);
        page.HasMore.Should().BeFalse();
        var call = _stripe.Requests.Single();
        call.Method.Should().Be(HttpMethod.Get);
        call.Path.Should().StartWith("/v1/payment_intents/search?query=").And.EndWith("&limit=10");
        Uri.UnescapeDataString(call.Path).Should()
            .Contain("customer:'cus_Test1' AND metadata['hostChargeKey']:'attempt-0001'");
    }

    /// <summary>
    /// A key with a quote or a backslash could break out of the query, and Stripe does not document how to escape a
    /// backslash, so it is refused before any request is made.
    /// </summary>
    /// <param name="key">A key that cannot be put into a search query.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("a'b")]
    [InlineData("a\"b")]
    [InlineData("a\\b")]
    [InlineData("a' OR metadata['x']:'y")]
    public async Task SearchPaymentIntentsAsync_RefusesAKeyThatCouldBreakTheQuery(string key)
    {
        var act = () => CreateClient().SearchPaymentIntentsAsync(StripeSamples.CustomerId, key, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        _stripe.Requests.Should().BeEmpty();
    }

    /// <summary>
    /// A charge confirms at once, off session, with the host key in the metadata and Stripe's key in the header.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentIntentAsync_ConfirmsOffSessionWithTheKeys()
    {
        _stripe.Enqueue(StripeSamples.Intent("succeeded", received: 1001));

        var intent = await CreateClient().CreatePaymentIntentAsync(Charge(), CancellationToken.None);

        intent.Status.Should().Be(StripeIntentStatus.Succeeded);
        var call = _stripe.Requests.Single();
        call.Path.Should().Be("/v1/payment_intents");
        call.IdempotencyKey.Should().Be("storedcharge-attempt-0001");
        call.Body.Should().Contain("amount=1001").And.Contain("currency=usd").And.Contain("customer=cus_Test1");
        call.Body.Should().Contain("payment_method=pm_Test1")
            .And.Contain("confirm=true")
            .And.Contain("off_session=true");
        call.Body.Should().Contain("metadata%5BhostChargeKey%5D=attempt-0001")
            .And.Contain("metadata%5BinvoiceReference%5D=INV-7");
    }

    /// <summary>A card Stripe refuses comes back as the intent with the reason, not as an exception.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CreatePaymentIntentAsync_ARefusedCard_IsTheIntentWithTheReason()
    {
        _stripe.Enqueue(HttpStatusCode.PaymentRequired, StripeSamples.CardError("authentication_required"));

        var intent = await CreateClient().CreatePaymentIntentAsync(Charge(), CancellationToken.None);

        intent.Status.Should().Be(StripeIntentStatus.RequiresPaymentMethod);
        intent.Error.Should().Be(StripePaymentError.AuthenticationRequired);
        intent.ChargeKey.Should().Be(StripeSamples.ChargeKey);
    }

    /// <summary>
    /// A refusal that is not about the card, even with a 402, is an exception, because it is unknown whether money
    /// moved.
    /// </summary>
    /// <param name="status">The refusing status.</param>
    /// <param name="body">The body of the refusal.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"invalid_request_error","code":"rate_limit"}}""")]
    [InlineData(
        HttpStatusCode.BadRequest, """{"error":{"type":"idempotency_error","code":"idempotency_key_in_use"}}""")]
    [InlineData(HttpStatusCode.PaymentRequired, """{"error":{"type":"api_error"}}""")]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    public async Task CreatePaymentIntentAsync_ARefusalThatIsNotTheCard_IsAnException(
        HttpStatusCode status, string body)
    {
        _stripe.Enqueue(status, body);

        var act = () => CreateClient().CreatePaymentIntentAsync(Charge(), CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.HttpStatus.Should().Be((int)status);
    }

    /// <summary>The confirmation names the card and the return address and carries its own key.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ConfirmPaymentIntentAsync_PostsTheMethodAndTheReturnAddress()
    {
        _stripe.Enqueue(StripeSamples.Intent("requires_action", redirectUrl: StripeSamples.AuthenticationUrl));

        var intent = await CreateClient().ConfirmPaymentIntentAsync(
            new StripeConfirmInstruction(
                StripeSamples.IntentId,
                StripeSamples.MethodId,
                "https://portal.example.com/back",
                "authenticate-attempt-0001"),
            CancellationToken.None);

        intent.ActionUrl.Should().Be(StripeSamples.AuthenticationUrl);
        var call = _stripe.Requests.Single();
        call.Path.Should().Be("/v1/payment_intents/pi_Test1/confirm");
        call.IdempotencyKey.Should().Be("authenticate-attempt-0001");
        call.Body.Should().Be("payment_method=pm_Test1&return_url=https%3A%2F%2Fportal.example.com%2Fback");
    }

    /// <summary>An id of the wrong shape is refused before any request is made, so it cannot alter a path.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EveryCall_RefusesAnIdOfTheWrongShapeBeforeSending()
    {
        var client = CreateClient();
        var calls = new List<Func<Task>>
        {
            () => client.GetCustomerAsync("cus_a/../x", CancellationToken.None),
            () => client.SetDefaultMethodAsync(StripeSamples.CustomerId, "pm_a?x", CancellationToken.None),
            () => client.GetSetupSessionAsync("cs_a/b", CancellationToken.None),
            () => client.GetPaymentMethodAsync("cus_Test1", CancellationToken.None),
            () => client.ListPaymentMethodsAsync("pm_Test1", CancellationToken.None),
            () => client.DetachPaymentMethodAsync("pm_a b", CancellationToken.None),
            () => client.ListPaymentIntentsAsync("cus_a&x=1", CancellationToken.None),
            () => client.SearchPaymentIntentsAsync("pm_Test1", StripeSamples.ChargeKey, CancellationToken.None),
            () => client.CreatePaymentIntentAsync(Charge() with { MethodId = "pm_a/b" }, CancellationToken.None),
            () => client.ConfirmPaymentIntentAsync(
                new StripeConfirmInstruction("pi_a/b", StripeSamples.MethodId, "https://portal.example.com/back", "k"),
                CancellationToken.None),
        };

        foreach (var call in calls)
        {
            await call.Should().ThrowAsync<ArgumentException>();
        }

        _stripe.Requests.Should().BeEmpty();
    }
}
