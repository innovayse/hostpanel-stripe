using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Infrastructure;

/// <summary>
/// <see cref="StripePaymentIntentReader"/>: the status and error words are read through explicit tables, and a word
/// that is not in a table can never be read as success.
/// </summary>
public sealed class StripePaymentIntentReaderTests
{
    /// <summary>Each status word maps to its state.</summary>
    /// <param name="word">Stripe's status word.</param>
    /// <param name="expectedName">
    /// The name of the state; a name, because the enum is internal and a public test method cannot take it.
    /// </param>
    [Theory]
    [InlineData("requires_payment_method", nameof(StripeIntentStatus.RequiresPaymentMethod))]
    [InlineData("requires_confirmation", nameof(StripeIntentStatus.RequiresConfirmation))]
    [InlineData("requires_action", nameof(StripeIntentStatus.RequiresAction))]
    [InlineData("processing", nameof(StripeIntentStatus.Processing))]
    [InlineData("requires_capture", nameof(StripeIntentStatus.RequiresCapture))]
    [InlineData("canceled", nameof(StripeIntentStatus.Canceled))]
    [InlineData("succeeded", nameof(StripeIntentStatus.Succeeded))]
    public void ParseStatus_MapsEachWord(string word, string expectedName)
    {
        StripePaymentIntentReader.ParseStatus(word).Should().Be(Enum.Parse<StripeIntentStatus>(expectedName));
    }

    /// <summary>A word outside the table, a different case and a missing word are unknown, never succeeded.</summary>
    /// <param name="word">A word that is not a status.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Succeeded")]
    [InlineData("success")]
    public void ParseStatus_ReadsAnythingElseAsUnknown(string? word)
    {
        StripePaymentIntentReader.ParseStatus(word).Should().Be(StripeIntentStatus.Unknown);
    }

    /// <summary>A reason is read only when an error object is present, so an intent without one has none.</summary>
    [Fact]
    public void FromJson_AnIntentWithoutAnErrorObject_HasNoReason()
    {
        var json = StripeSamples.Intent("requires_payment_method");

        StripePaymentIntentReader.FromJson(StripeSamples.Parse(json)).Error.Should().Be(StripePaymentError.None);
    }

    /// <summary>
    /// The error code and the decline code together decide the reason, through the documented tables.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="declineCode">The decline code, or null.</param>
    /// <param name="expectedName">
    /// The name of the reason; a name, because the enum is internal and a public test method cannot take it.
    /// </param>
    [Theory]
    [InlineData("card_declined", null, nameof(StripePaymentError.Declined))]
    [InlineData("card_declined", "insufficient_funds", nameof(StripePaymentError.Declined))]
    [InlineData("card_declined", "try_again_later", nameof(StripePaymentError.Retryable))]
    [InlineData("card_declined", "authentication_required", nameof(StripePaymentError.AuthenticationRequired))]
    [InlineData("processing_error", null, nameof(StripePaymentError.Retryable))]
    [InlineData("authentication_not_handled", null, nameof(StripePaymentError.AuthenticationRequired))]
    [InlineData("expired_card", null, nameof(StripePaymentError.Declined))]
    [InlineData("payment_method_provider_decline", null, nameof(StripePaymentError.Declined))]
    [InlineData("a_code_added_after_this_was_written", null, nameof(StripePaymentError.Unrecognized))]
    public void FromJson_ReadsTheReasonFromTheCodeAndTheDeclineCode(
        string code, string? declineCode, string expectedName)
    {
        var json = StripeSamples.Intent("requires_payment_method", errorCode: code, declineCode: declineCode);

        StripePaymentIntentReader.FromJson(StripeSamples.Parse(json)).Error
            .Should().Be(Enum.Parse<StripePaymentError>(expectedName));
    }

    /// <summary>
    /// An error object without a code is unrecognized, not a refusal.
    /// </summary>
    [Fact]
    public void FromJson_AnErrorObjectWithoutACode_IsUnrecognized()
    {
        var intent = StripeSamples.Parse(StripeSamples.Intent("requires_payment_method"));
        var error = StripeSamples.Parse("""{"type":"card_error"}""");

        StripePaymentIntentReader.FromJson(intent, error).Error.Should().Be(StripePaymentError.Unrecognized);
    }

    /// <summary>
    /// A succeeded intent is read with its amount, currency, customer and the host key from its metadata.
    /// </summary>
    [Fact]
    public void FromJson_ReadsASucceededIntent()
    {
        var json = StripeSamples.Intent("succeeded", received: 1001);

        var intent = StripePaymentIntentReader.FromJson(StripeSamples.Parse(json));

        intent.Id.Should().Be(StripeSamples.IntentId);
        intent.Status.Should().Be(StripeIntentStatus.Succeeded);
        intent.AmountReceived.Should().Be(1001);
        intent.Currency.Should().Be("usd");
        intent.CustomerId.Should().Be(StripeSamples.CustomerId);
        intent.ChargeKey.Should().Be(StripeSamples.ChargeKey);
        intent.Error.Should().Be(StripePaymentError.None);
        intent.ActionUrl.Should().BeNull();
    }

    /// <summary>The last payment error of an intent gives the reason and the plain code.</summary>
    [Fact]
    public void FromJson_ReadsTheLastPaymentError()
    {
        var json = StripeSamples.Intent("requires_payment_method", errorCode: "authentication_required");

        var intent = StripePaymentIntentReader.FromJson(StripeSamples.Parse(json));

        intent.Error.Should().Be(StripePaymentError.AuthenticationRequired);
        intent.ErrorCode.Should().Be("authentication_required");
    }

    /// <summary>
    /// The error of a refused call wins over the intent's own, and a code that is a sentence is dropped, which leaves
    /// the reason unrecognized.
    /// </summary>
    [Fact]
    public void FromJson_ReadsTheErrorOfARefusedCall_WithoutASentence()
    {
        var intent = StripeSamples.Parse(StripeSamples.Intent("requires_payment_method"));
        var error = StripeSamples.Parse("""{"type":"card_error","code":"Your card was declined."}""");

        var read = StripePaymentIntentReader.FromJson(intent, error);

        read.Error.Should().Be(StripePaymentError.Unrecognized);
        read.ErrorCode.Should().BeNull();
    }

    /// <summary>The page the payer authenticates on is read from the next action.</summary>
    [Fact]
    public void FromJson_ReadsTheAuthenticationPage()
    {
        var json = StripeSamples.Intent("requires_action", redirectUrl: StripeSamples.AuthenticationUrl);

        StripePaymentIntentReader.FromJson(StripeSamples.Parse(json)).ActionUrl.Should().Be(
            StripeSamples.AuthenticationUrl);
    }

    /// <summary>An object without an id is not an intent.</summary>
    [Fact]
    public void FromJson_RefusesAnObjectWithoutAnId()
    {
        var act = () => StripePaymentIntentReader.FromJson(StripeSamples.Parse("""{"status":"succeeded"}"""));

        act.Should().Throw<JsonException>();
    }

    /// <summary>A list is read item by item, with the flag that tells whether older items exist.</summary>
    [Fact]
    public void PageFromJson_ReadsTheItemsAndTheFlag()
    {
        var json = StripeSamples.List(
            true, StripeSamples.Intent("succeeded", received: 5), StripeSamples.Intent("canceled", id: "pi_Test2"));

        var page = StripePaymentIntentReader.PageFromJson(StripeSamples.Parse(json));

        page.Items.Select(item => item.Id).Should().Equal(StripeSamples.IntentId, "pi_Test2");
        page.HasMore.Should().BeTrue();
    }

    /// <summary>A search result is read like a list: it carries the same items and the same flag.</summary>
    [Fact]
    public void PageFromJson_ReadsASearchResultLikeAList()
    {
        var json = StripeSamples.SearchResult(false, StripeSamples.Intent("succeeded", received: 5));

        var page = StripePaymentIntentReader.PageFromJson(StripeSamples.Parse(json));

        page.Items.Select(item => item.Id).Should().Equal(StripeSamples.IntentId);
        page.HasMore.Should().BeFalse();
    }

    /// <summary>An answer without a data array is not a list.</summary>
    [Fact]
    public void PageFromJson_RefusesAnAnswerWithoutAnArray()
    {
        var act = () => StripePaymentIntentReader.PageFromJson(StripeSamples.Parse("""{"object":"list"}"""));

        act.Should().Throw<JsonException>();
    }
}
