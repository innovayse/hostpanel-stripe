using System.Net;
using Hostpanel.Sdk.Plugins.Http;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;
using Microsoft.Extensions.Time.Testing;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Infrastructure;

/// <summary>
/// <see cref="StripeTransport"/> against an in-process stand-in for the Stripe API: where the secret key travels, the
/// failure kinds, the limit on the size of an answer, the check of the host an answer came from, and the timeout on a
/// clock the test drives.
/// </summary>
public sealed class StripeTransportTests
{
    /// <summary>A secret key distinctive enough to find anywhere it must not be.</summary>
    private const string SecretKey = "sk_test_UNIQUE_MARKER_123";

    /// <summary>The path of a call every test makes.</summary>
    private const string CustomerPath = "/v1/customers/cus_Test1";

    /// <summary>The stand-in for the Stripe API.</summary>
    private readonly StubStripeHandler _stripe = new();

    /// <summary>Builds a transport wired to the stand-in API.</summary>
    /// <param name="clock">The clock the timeout runs on; the system clock when null.</param>
    /// <returns>The transport under test.</returns>
    private StripeTransport CreateTransport(TimeProvider? clock = null)
    {
        return new StripeTransport(new HttpClient(_stripe), SecretKey, clock ?? TimeProvider.System);
    }

    /// <summary>Runs a plain GET through the transport.</summary>
    /// <param name="transport">The transport.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The task of the call.</returns>
    private static Task GetAsync(StripeTransport transport, CancellationToken ct = default)
    {
        return transport.SendAsync(HttpMethod.Get, CustomerPath, null, null, ct);
    }

    /// <summary>Runs a GET and returns the exception it fails with.</summary>
    /// <param name="transport">The transport.</param>
    /// <returns>The failure.</returns>
    private static async Task<StripeApiException> FailureOfAsync(StripeTransport transport)
    {
        var act = () => GetAsync(transport);
        return (await act.Should().ThrowAsync<StripeApiException>()).Which;
    }

    /// <summary>The secret key is sent in the Authorization header and in no other part of the request.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_SendsTheSecretKeyOnlyInTheAuthorizationHeader()
    {
        var form = new List<KeyValuePair<string, string>> { new("email", "a@example.com") };
        _stripe.Enqueue("""{"id":"x"}""");
        await CreateTransport().SendAsync(HttpMethod.Post, CustomerPath, form, "key-1", CancellationToken.None);

        var call = _stripe.Requests.Single();
        call.Authorization.Should().Be("Bearer " + SecretKey);
        call.Host.Should().Be("api.stripe.com");
        call.Path.Should().NotContain(SecretKey);
        call.Body.Should().NotContain(SecretKey);
        call.IdempotencyKey.Should().Be("key-1");
        call.StripeVersion.Should().Be(StripeTransport.ApiVersion);
        call.Body.Should().Be("email=a%40example.com");
    }

    /// <summary>A 429 is a rate limit failure, so a caller can repeat the call later.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_TooManyRequests_IsRateLimited()
    {
        _stripe.Enqueue(
            HttpStatusCode.TooManyRequests, """{"error":{"type":"invalid_request_error","code":"rate_limit"}}""");

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.RateLimited);
        thrown.HttpStatus.Should().Be(429);
        thrown.ErrorCode.Should().Be("rate_limit");
        thrown.InnerException.Should().BeNull();
    }

    /// <summary>A 500 and above is a server failure, so a caller can repeat the call later.</summary>
    /// <param name="status">A server failure status.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task SendAsync_AServerFailureStatus_IsAServerError(HttpStatusCode status)
    {
        _stripe.Enqueue(status, "<html>upstream</html>");

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.ServerError);
        thrown.HttpStatus.Should().Be((int)status);
    }

    /// <summary>Another failure status is a refusal, with Stripe's plain code and without its sentence.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_ARefusal_KeepsOnlyThePlainCodes()
    {
        _stripe.Enqueue(
            HttpStatusCode.BadRequest,
            """{"error":{"type":"api_error","code":"parameter_invalid","message":"VENDOR-MESSAGE-MARKER"}}""");

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.HttpStatus);
        thrown.ErrorType.Should().Be("api_error");
        thrown.ErrorCode.Should().Be("parameter_invalid");
        thrown.Message.Should().NotContain("VENDOR-MESSAGE-MARKER");
    }

    /// <summary>A code that is not a plain machine word is dropped instead of reaching the message.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_ACodeThatIsASentence_IsDropped()
    {
        _stripe.Enqueue(
            HttpStatusCode.BadRequest,
            """{"error":{"type":"Bad Request Error","code":"Your key sk_live_x is wrong"}}""");

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.ErrorType.Should().BeNull();
        thrown.ErrorCode.Should().BeNull();
        thrown.Message.Should().NotContain("sk_live_x");
    }

    /// <summary>A success body that is not a JSON object is an invalid response.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_ASuccessThatIsNotAnObject_IsAnInvalidResponse()
    {
        _stripe.Enqueue("<html>not json</html>");

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.InvalidResponse);
        thrown.ErrorType.Should().Be("invalid_response");
    }

    /// <summary>An answer that announces more than the limit is refused without reading a byte of it.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_AnAnnouncedOversizeBody_IsRefused()
    {
        var content = new StringContent("{}");
        content.Headers.ContentLength = StripeTransport.MaxResponseBytes + 1L;
        _stripe.EnqueueContent(content);

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.InvalidResponse);
    }

    /// <summary>An answer that does not announce its size is abandoned as soon as it passes the limit.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_AnUnannouncedOversizeBody_IsAbandonedAtTheLimit()
    {
        var stream = new ChunkedStream(StripeTransport.MaxResponseBytes * 4L);
        _stripe.EnqueueContent(new StreamContent(stream));

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.InvalidResponse);
        stream.Produced.Should().BeLessThanOrEqualTo(StripeTransport.MaxResponseBytes + 8192L);
    }

    /// <summary>A body that breaks after the headers is reported as a transport failure without the cause.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_ABrokenBody_IsATransportFailureWithoutTheCause()
    {
        _stripe.EnqueueContent(new StreamContent(new FailingReadStream()));

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.Transport);
        thrown.Message.Should().NotContain(FailingReadStream.Detail);
        thrown.InnerException.Should().BeNull();
    }

    /// <summary>A connection failure is a transport failure without the address in the cause.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_AConnectionFailure_IsATransportFailureWithoutTheCause()
    {
        _stripe.EnqueueFailure(new HttpRequestException("connect failed to https://api.stripe.com"));

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.Transport);
        thrown.HttpStatus.Should().Be(0);
        thrown.Message.Should().NotContain("connect failed");
        thrown.InnerException.Should().BeNull();
    }

    /// <summary>An answer that says it came from another host, or over clear text, is never believed.</summary>
    /// <param name="address">The address the answer claims to come from.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Theory]
    [InlineData("https://evil.example.com/v1/customers/cus_Test1")]
    [InlineData("http://api.stripe.com/v1/customers/cus_Test1")]
    [InlineData("https://api.stripe.com.evil.example.com/v1/customers/cus_Test1")]
    public async Task SendAsync_AnAnswerFromAnotherHost_IsRefused(string address)
    {
        _stripe.EnqueueFrom("""{"id":"cus_Test1"}""", new Uri(address));

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.RedirectedAway);
        thrown.Message.Should().NotContain("evil");
    }

    /// <summary>A call that gets no answer within thirty seconds on the clock ends as a timeout.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_NoAnswerForThirtySecondsOnTheClock_IsATimeout()
    {
        var clock = new FakeTimeProvider();
        _stripe.EnqueueHang();
        var pending = GetAsync(CreateTransport(clock));

        clock.Advance(TimeSpan.FromSeconds(29));
        pending.IsCompleted.Should().BeFalse("the timeout has not passed yet");
        clock.Advance(TimeSpan.FromSeconds(2));

        var act = () => pending;
        var thrown = (await act.Should().ThrowAsync<StripeApiException>()).Which;
        thrown.Kind.Should().Be(StripeFailureKind.Timeout);
        thrown.ErrorType.Should().Be("timeout");
    }

    /// <summary>A cancellation the caller asked for stays a cancellation and is not reported as a timeout.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_ACancellationOfTheCaller_StaysACancellation()
    {
        _stripe.EnqueueHang();
        using var cancel = new CancellationTokenSource();
        var pending = GetAsync(CreateTransport(new FakeTimeProvider()), cancel.Token);

        await cancel.CancelAsync();

        var act = () => pending;
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    /// <summary>
    /// A redirect answer reaches the transport as it is and is reported as a refusal, never followed to the address it
    /// names, so the secret key is never sent anywhere else.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task SendAsync_ARedirectAnswer_IsARefusalAndIsNotFollowed()
    {
        _stripe.Enqueue(HttpStatusCode.Found, string.Empty);

        var thrown = await FailureOfAsync(CreateTransport());

        thrown.Kind.Should().Be(StripeFailureKind.HttpStatus);
        thrown.HttpStatus.Should().Be(302);
        _stripe.Requests.Should().ContainSingle();
    }

    /// <summary>
    /// The SDK's redirect contract holds for the kind of client the transport is given: a client that does not follow
    /// redirects, which is what a host of 3.7.0 or later hands to a plugin.
    /// </summary>
    /// <returns>A task that completes when the check has passed.</returns>
    [Fact]
    public async Task Client_ThatDoesNotFollowRedirects_MeetsThePluginHttpContract()
    {
        await PluginHttpContract.AssertRedirectIsNotFollowedAsync(
            () => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }));
    }

    /// <summary>
    /// The exchange reports a refusal as an answer, so a caller can read an object the refusal carries.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [Fact]
    public async Task ExchangeAsync_AFailureStatus_IsAnAnswerAndNotAnException()
    {
        _stripe.Enqueue(HttpStatusCode.PaymentRequired, StripeSamples.CardError());

        var reply = await CreateTransport().ExchangeAsync(
            HttpMethod.Get, CustomerPath, null, null, CancellationToken.None);

        reply.Status.Should().Be(402);
        reply.IsSuccess.Should().BeFalse();
        reply.Body.GetProperty("error").GetProperty("code").GetString().Should().Be("card_declined");
    }
}
