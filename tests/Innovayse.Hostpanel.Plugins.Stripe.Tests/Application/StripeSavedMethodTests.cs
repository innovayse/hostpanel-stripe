using System.Net;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>
/// The use cases that keep a client's cards at Stripe, against an in-process stand-in for the Stripe API: the customer
/// is found or created once, a card is saved on Stripe's own page, saved cards are listed live, and a card is only ever
/// changed when it is attached to the customer it is used with.
/// </summary>
public sealed class StripeSavedMethodTests
{
    /// <summary>The page the payer returns to.</summary>
    private const string ReturnUrl = "https://portal.example.com/cards";

    /// <summary>The body Stripe answers an unknown object with.</summary>
    private const string Missing = """{"error":{"type":"invalid_request_error","code":"resource_missing"}}""";

    /// <summary>The gateway and its stand-in API.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>Gets the stand-in for the Stripe API.</summary>
    private StubStripeHandler Stripe => _harness.Stripe;

    /// <summary>Builds a context that asks for the customer of a client.</summary>
    /// <param name="reference">The client reference.</param>
    /// <returns>The context.</returns>
    private static CredentialCustomerContext Client(string reference = StripeSamples.ClientReference)
    {
        return new CredentialCustomerContext(reference, "ann@example.com", "  Ann Example  ");
    }

    /// <summary>A customer already stored under the reference is reused and none is created.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EnsureCustomerAsync_ReusesTheCustomerOfTheReference()
    {
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Customer()));

        var result = await _harness.Create().EnsureCustomerAsync(Client(), CancellationToken.None);

        result.CustomerRef.Should().Be(StripeSamples.CustomerId);
        Stripe.Requests.Should().ContainSingle().Which.Method.Should().Be(HttpMethod.Get);
    }

    /// <summary>
    /// With no customer found one is created, with the reference, the cleaned contact details and a key.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EnsureCustomerAsync_CreatesTheCustomerWhenNoneIsFound()
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Customer());

        var result = await _harness.Create().EnsureCustomerAsync(Client(), CancellationToken.None);

        result.CustomerRef.Should().Be(StripeSamples.CustomerId);
        var create = Stripe.Requests[1];
        create.Method.Should().Be(HttpMethod.Post);
        create.Path.Should().Be("/v1/customers");
        create.Body.Should().Contain("metadata%5BclientReference%5D=client-7").And.Contain("email=ann%40example.com");
        create.Body.Should().Contain("name=Ann+Example");
        create.IdempotencyKey.Should().StartWith("customer-client-7-");
    }

    /// <summary>Asking twice for the same reference sends the same key, so Stripe answers one customer.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EnsureCustomerAsync_AskingTwice_SendsTheSameCreateKey()
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Customer());
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Customer());
        var gateway = _harness.Create();

        await gateway.EnsureCustomerAsync(Client(), CancellationToken.None);
        await gateway.EnsureCustomerAsync(Client(), CancellationToken.None);

        Stripe.Requests[1].IdempotencyKey.Should().Be(Stripe.Requests[3].IdempotencyKey);
    }

    /// <summary>
    /// A customer found by the search is used only when its own reference is exactly the one asked for.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EnsureCustomerAsync_IgnoresASearchHitOfAnotherReference()
    {
        Stripe.Enqueue(StripeSamples.List(
            false,
            StripeSamples.Customer(StripeSamples.OtherCustomerId, "client-70"),
            StripeSamples.Customer("cus_NoRef", null)));
        Stripe.Enqueue(StripeSamples.Customer());

        var result = await _harness.Create().EnsureCustomerAsync(Client(), CancellationToken.None);

        result.CustomerRef.Should().Be(StripeSamples.CustomerId);
        Stripe.Requests.Should().HaveCount(2);
    }

    /// <summary>When duplicates exist the oldest customer is the one answered, every time.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EnsureCustomerAsync_WithDuplicates_AnswersTheOldest()
    {
        Stripe.Enqueue(StripeSamples.List(
            false,
            StripeSamples.Customer("cus_New", created: 200),
            StripeSamples.Customer("cus_Old", created: 100)));

        var result = await _harness.Create().EnsureCustomerAsync(Client(), CancellationToken.None);

        result.CustomerRef.Should().Be("cus_Old");
    }

    /// <summary>A reference that could break out of the search query is refused before any request is made.</summary>
    /// <param name="reference">An unusable reference.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("")]
    [InlineData("a' OR 1")]
    [InlineData("a\"b")]
    public async Task EnsureCustomerAsync_RefusesAnUnusableReference(string reference)
    {
        var act = () => _harness.Create().EnsureCustomerAsync(Client(reference), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A created customer that does not carry the reference is not believed.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EnsureCustomerAsync_ACreatedCustomerOfAnotherReference_IsAnInvalidResponse()
    {
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(StripeSamples.Customer(reference: "client-99"));

        var act = () => _harness.Create().EnsureCustomerAsync(Client(), CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>A save session is Stripe's page in redirect mode, with no client token.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task BeginSaveMethodAsync_OpensStripesPageInRedirectMode()
    {
        Stripe.Enqueue(
            StripeSamples.SetupSession("open", null, null, url: "https://checkout.stripe.com/c/pay/cs_test_setup1"));

        var session = await _harness.Create().BeginSaveMethodAsync(
            new SaveMethodContext(StripeSamples.CustomerId, ReturnUrl), CancellationToken.None);

        session.SessionId.Should().Be(StripeSamples.SessionId);
        session.Mode.Should().Be(SaveMethodMode.Redirect);
        session.ClientToken.Should().BeNull();
        session.RedirectUrl.Should().Be("https://checkout.stripe.com/c/pay/cs_test_setup1");
        Stripe.Requests.Single().Body.Should().Contain("mode=setup");
    }

    /// <summary>
    /// A customer of the wrong shape or a return address that is not https is refused before any request is made.
    /// </summary>
    /// <param name="customer">The customer reference.</param>
    /// <param name="returnUrl">The return address.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("pm_Test1", ReturnUrl)]
    [InlineData("cus_a/b", ReturnUrl)]
    [InlineData(StripeSamples.CustomerId, "http://portal.example.com/cards")]
    [InlineData(StripeSamples.CustomerId, "/cards")]
    public async Task BeginSaveMethodAsync_RefusesABadCustomerOrReturnAddress(string customer, string returnUrl)
    {
        var act = () => _harness.Create().BeginSaveMethodAsync(
            new SaveMethodContext(customer, returnUrl), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A session whose page is not https is not handed to the payer.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task BeginSaveMethodAsync_ASessionWithoutAnHttpsPage_IsAnInvalidResponse()
    {
        Stripe.Enqueue(StripeSamples.SetupSession("open", null, null, url: "http://checkout.stripe.com/c/pay/x"));

        var act = () => _harness.Create().BeginSaveMethodAsync(
            new SaveMethodContext(StripeSamples.CustomerId, ReturnUrl), CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>A finished session answers the stored card with its display members and the default flag.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_AnswersTheStoredCard()
    {
        Stripe.Enqueue(StripeSamples.SetupSession(method: StripeSamples.Method()));
        Stripe.Enqueue(StripeSamples.Customer(defaultMethod: StripeSamples.MethodId));

        var result = await _harness.Create().CompleteSaveMethodAsync(StripeSamples.SessionId, CancellationToken.None);

        result.Saved.Should().BeTrue();
        result.Method.Should().Be(new SavedMethod(StripeSamples.MethodId, "Visa", "4242", 12, 2030, true));
    }

    /// <summary>Completing a finished session again answers the same card, as the SDK contract helper checks.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_IsIdempotentPerSession()
    {
        for (var call = 0; call < 3; call++)
        {
            Stripe.Enqueue(StripeSamples.SetupSession(method: StripeSamples.Method()));
            Stripe.Enqueue(StripeSamples.Customer());
        }

        var result = await StoredCredentialContract.AssertCompleteSaveMethodIsIdempotentAsync(
            _harness.Create(), StripeSamples.SessionId, 3, CancellationToken.None);

        result.Saved.Should().BeTrue();
        Stripe.Requests.Count(request => request.Method == HttpMethod.Post).Should().Be(
            0, "completing a session only reads");
    }

    /// <summary>
    /// A session the payer abandoned, one that expired and one Stripe does not know all answer not saved, and repeat.
    /// </summary>
    /// <param name="status">The status of the session.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("open")]
    [InlineData("expired")]
    public async Task CompleteSaveMethodAsync_AnUnfinishedSession_IsNotSavedEveryTime(string status)
    {
        for (var call = 0; call < 3; call++)
        {
            Stripe.Enqueue(StripeSamples.SetupSession(status, null));
        }

        var result = await StoredCredentialContract.AssertCompleteSaveMethodIsIdempotentAsync(
            _harness.Create(), StripeSamples.SessionId, 3, CancellationToken.None);

        result.Saved.Should().BeFalse();
        result.Method.Should().BeNull();
    }

    /// <summary>A session Stripe does not know answers not saved and does not throw.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_AnUnknownSession_IsNotSavedWithoutThrowing()
    {
        for (var call = 0; call < 3; call++)
        {
            Stripe.Enqueue(HttpStatusCode.NotFound, Missing);
        }

        var result = await StoredCredentialContract.AssertCompleteSaveMethodIsIdempotentAsync(
            _harness.Create(), StripeSamples.SessionId, 3, CancellationToken.None);

        result.Saved.Should().BeFalse();
    }

    /// <summary>An id that cannot be a session of ours is not saved, and no request is made for it.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_AnIdOfTheWrongShape_IsNotSavedWithoutARequest()
    {
        var result = await _harness.Create().CompleteSaveMethodAsync("cs_a/../b", CancellationToken.None);

        result.Saved.Should().BeFalse();
        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>
    /// A stored method that is not a card, or is attached to another customer, is not reported as saved.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_AMethodThatIsNotACardOfTheCustomer_IsNotSaved()
    {
        Stripe.Enqueue(StripeSamples.SetupSession(method: StripeSamples.Method(type: "us_bank_account")));
        Stripe.Enqueue(
            StripeSamples.SetupSession(method: StripeSamples.Method(customer: StripeSamples.OtherCustomerId)));
        var gateway = _harness.Create();

        var notCard = await gateway.CompleteSaveMethodAsync(StripeSamples.SessionId, CancellationToken.None);
        var otherCustomer = await gateway.CompleteSaveMethodAsync(StripeSamples.SessionId, CancellationToken.None);

        notCard.Saved.Should().BeFalse();
        otherCustomer.Saved.Should().BeFalse();
    }

    /// <summary>A session answer for another session than the one asked about is not believed.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_AnAnswerForAnotherSession_IsAnInvalidResponse()
    {
        Stripe.Enqueue(StripeSamples.SetupSession(id: "cs_test_other", method: StripeSamples.Method()));

        var act = () => _harness.Create().CompleteSaveMethodAsync(StripeSamples.SessionId, CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>A failure of Stripe is raised, not read as an abandoned session, so the host can ask again.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_AServerFailure_IsRaised()
    {
        Stripe.Enqueue(HttpStatusCode.ServiceUnavailable, "{}");

        var act = () => _harness.Create().CompleteSaveMethodAsync(StripeSamples.SessionId, CancellationToken.None);

        (await act.Should().ThrowAsync<StripeApiException>()).Which.HttpStatus.Should().Be(503);
    }

    /// <summary>
    /// Saved cards are listed live with the default one flagged, and a brand outside the table is not shown.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ListMethodsAsync_ListsTheCardsWithTheDefaultFlagged()
    {
        Stripe.Enqueue(StripeSamples.Customer(defaultMethod: "pm_Second"));
        Stripe.Enqueue(StripeSamples.List(
            false,
            StripeSamples.Method(),
            StripeSamples.Method("pm_Second", brand: "amex", last4: "0005", month: 1, year: 2031),
            StripeSamples.Method("pm_Third", brand: "evil<script>", last4: "12ab")));
        Stripe.Enqueue(StripeSamples.List(false));

        var methods = await _harness.Create().ListMethodsAsync(StripeSamples.CustomerId, CancellationToken.None);

        methods.Should().Equal(
            new SavedMethod(StripeSamples.MethodId, "Visa", "4242", 12, 2030, false),
            new SavedMethod("pm_Second", "American Express", "0005", 1, 2031, true),
            new SavedMethod("pm_Third", null, null, 12, 2030, false));
    }

    /// <summary>
    /// A SEPA bank account is listed as a bank account with no brand and no expiry, so the host does not draw it as a
    /// card; a card stays a card.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ListMethodsAsync_ABankAccount_IsABankAccountWithNoBrandAndNoExpiry()
    {
        Stripe.Enqueue(StripeSamples.Customer(defaultMethod: "pm_Bank"));
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Method()));
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Method("pm_Bank", type: "sepa_debit", last4: "3000")));

        var methods = await _harness.Create().ListMethodsAsync(StripeSamples.CustomerId, CancellationToken.None);

        methods.Should().HaveCount(2);
        methods[0].Kind.Should().Be(SavedMethodKind.Card);
        methods[1].Should().Be(
            new SavedMethod("pm_Bank", null, "3000", 0, 0, true) { Kind = SavedMethodKind.BankAccount });
        methods[1].HasExpiry.Should().BeFalse();
    }

    /// <summary>A bank account the payer saved on Stripe's page is reported as saved.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task CompleteSaveMethodAsync_ASepaBankAccountOfTheCustomer_IsSaved()
    {
        Stripe.Enqueue(StripeSamples.SetupSession(method: StripeSamples.Method(type: "sepa_debit", last4: "3000")));
        Stripe.Enqueue(StripeSamples.Customer());

        var result = await _harness.Create().CompleteSaveMethodAsync(StripeSamples.SessionId, CancellationToken.None);

        result.Saved.Should().BeTrue();
        result.Method.Should().Be(
            new SavedMethod(StripeSamples.MethodId, null, "3000", 0, 0, false) { Kind = SavedMethodKind.BankAccount });
    }

    /// <summary>
    /// The setup page offers a card alone by default, and a SEPA bank account too only when the setting offers it and
    /// the instance charges in euro; the currency is sent only then.
    /// </summary>
    /// <param name="types">The saved <c>payment_method_types</c> setting.</param>
    /// <param name="currency">The currency of the instance.</param>
    /// <param name="offersTheBankDebit">Whether the page offers a bank debit.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(null, "EUR", false)]
    [InlineData("card,sepa_debit", "EUR", true)]
    [InlineData("card,sepa_debit", "USD", false)]
    [InlineData("card,bacs_debit", "GBP", false)]
    public async Task BeginSaveMethodAsync_OffersTheBankDebitOnlyWhenTheSettingAndTheCurrencyAllowIt(
        string? types, string currency, bool offersTheBankDebit)
    {
        Stripe.Enqueue(StripeSamples.SetupSession("open", null, null, url: "https://checkout.stripe.com/c/pay/x"));
        var gateway = _harness.Create(new()
        {
            ["integration:stripe:payment_method_types"] = types,
            ["integration:stripe:currency"] = currency,
        });

        await gateway.BeginSaveMethodAsync(
            new SaveMethodContext(StripeSamples.CustomerId, ReturnUrl), CancellationToken.None);

        var body = Stripe.Requests.Single().Body;
        body.Should().Contain("payment_method_types%5B0%5D=card");
        if (offersTheBankDebit)
        {
            body.Should().Contain("payment_method_types%5B1%5D=sepa_debit").And.Contain("currency=eur");
        }
        else
        {
            body.Should().NotContain("sepa_debit").And.NotContain("bacs_debit").And.NotContain("currency");
        }
    }

    /// <summary>A default can be set on a bank account attached to the customer.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SetDefaultMethodAsync_AcceptsABankAccountAttachedToTheCustomer()
    {
        Stripe.Enqueue(StripeSamples.Method(type: "sepa_debit", last4: "3000"));
        Stripe.Enqueue(StripeSamples.Customer(defaultMethod: StripeSamples.MethodId));

        await _harness.Create().SetDefaultMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        Stripe.Requests[1].Path.Should().Be("/v1/customers/cus_Test1");
    }

    /// <summary>A listed method that belongs to another customer is not passed on.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ListMethodsAsync_AMethodOfAnotherCustomer_IsAnInvalidResponse()
    {
        Stripe.Enqueue(StripeSamples.Customer());
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Method(customer: StripeSamples.OtherCustomerId)));
        Stripe.Enqueue(StripeSamples.List(false));

        var act = () => _harness.Create().ListMethodsAsync(StripeSamples.CustomerId, CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>A customer reference of the wrong shape is refused for every call before a request is made.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task EveryCall_RefusesAReferenceOfTheWrongShape()
    {
        var gateway = _harness.Create();
        var calls = new List<Func<Task>>
        {
            () => gateway.ListMethodsAsync("pm_Test1", CancellationToken.None),
            () => gateway.SetDefaultMethodAsync("cus_a b", StripeSamples.MethodId, CancellationToken.None),
            () => gateway.SetDefaultMethodAsync(StripeSamples.CustomerId, "cus_Test1", CancellationToken.None),
            () => gateway.RemoveMethodAsync(StripeSamples.CustomerId, "pm_a/b", CancellationToken.None),
            () => gateway.RemoveMethodAsync("cs_Test1", StripeSamples.MethodId, CancellationToken.None),
        };

        foreach (var call in calls)
        {
            await call.Should().ThrowAsync<ArgumentException>();
        }

        Stripe.Requests.Should().BeEmpty();
    }

    /// <summary>A card attached to the customer becomes its default.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SetDefaultMethodAsync_SetsTheDefaultOfAnAttachedCard()
    {
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.Enqueue(StripeSamples.Customer(defaultMethod: StripeSamples.MethodId));

        await _harness.Create().SetDefaultMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        Stripe.Requests[1].Path.Should().Be("/v1/customers/cus_Test1");
        Stripe.Requests[1].Body.Should().Contain("pm_Test1");
    }

    /// <summary>
    /// A card of another customer, or one Stripe does not know, is refused and the default is not changed.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SetDefaultMethodAsync_RefusesACardThatIsNotAttached()
    {
        Stripe.Enqueue(StripeSamples.Method(customer: StripeSamples.OtherCustomerId));
        Stripe.Enqueue(HttpStatusCode.NotFound, Missing);
        var gateway = _harness.Create();

        var other = () => gateway.SetDefaultMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);
        var unknown = () => gateway.SetDefaultMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        await other.Should().ThrowAsync<ArgumentException>();
        await unknown.Should().ThrowAsync<ArgumentException>();
        Stripe.Requests.Should().OnlyContain(request => request.Method == HttpMethod.Get);
    }

    /// <summary>A default that Stripe does not confirm is not reported as set.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SetDefaultMethodAsync_AnUnconfirmedDefault_IsAnInvalidResponse()
    {
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.Enqueue(StripeSamples.Customer(defaultMethod: null));

        var act = () => _harness.Create().SetDefaultMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>A card attached to the customer is detached.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RemoveMethodAsync_DetachesAnAttachedCard()
    {
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.Enqueue(StripeSamples.Method(customer: null));

        await _harness.Create().RemoveMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        Stripe.Requests[1].Method.Should().Be(HttpMethod.Post);
        Stripe.Requests[1].Path.Should().Be("/v1/payment_methods/pm_Test1/detach");
    }

    /// <summary>A card of another customer, or one already gone, is left alone and removing it succeeds.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RemoveMethodAsync_LeavesACardThatIsNotThisCustomersAlone()
    {
        Stripe.Enqueue(StripeSamples.Method(customer: StripeSamples.OtherCustomerId));
        Stripe.Enqueue(StripeSamples.Method(customer: null));
        Stripe.Enqueue(HttpStatusCode.NotFound, Missing);
        var gateway = _harness.Create();

        await gateway.RemoveMethodAsync(StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);
        await gateway.RemoveMethodAsync(StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);
        await gateway.RemoveMethodAsync(StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        Stripe.Requests.Should().HaveCount(3).And.OnlyContain(request => request.Method == HttpMethod.Get);
    }

    /// <summary>A detach Stripe does not confirm is not reported as done.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task RemoveMethodAsync_AnUnconfirmedDetach_IsAnInvalidResponse()
    {
        Stripe.Enqueue(StripeSamples.Method());
        Stripe.Enqueue(StripeSamples.Method());

        var act = () => _harness.Create().RemoveMethodAsync(
            StripeSamples.CustomerId, StripeSamples.MethodId, CancellationToken.None);

        await act.Should().ThrowAsync<StripeApiException>();
    }

    /// <summary>The secret key never reaches a log line, and no card number passes through the plugin.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task TheSecretKey_NeverReachesTheLog()
    {
        Stripe.Enqueue(StripeSamples.Customer(defaultMethod: StripeSamples.MethodId));
        Stripe.Enqueue(StripeSamples.List(false, StripeSamples.Method()));
        Stripe.Enqueue(StripeSamples.List(false));
        Stripe.Enqueue(
            HttpStatusCode.Unauthorized,
            """{"error":{"type":"invalid_request_error","message":"Invalid API Key sk_test_UNIQUE_MARKER_123"}}""");
        var gateway = _harness.Create();

        await gateway.ListMethodsAsync(StripeSamples.CustomerId, CancellationToken.None);
        var act = () => gateway.ListMethodsAsync(StripeSamples.CustomerId, CancellationToken.None);
        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;

        thrown.Message.Should().NotContain(StripeGatewayHarness.SecretKey);
        _harness.Log.Messages.Should().NotContain(
            message => message.Contains(StripeGatewayHarness.SecretKey, StringComparison.Ordinal));
    }
}
