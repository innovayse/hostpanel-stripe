using System.Text;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Domain;

/// <summary><see cref="StripeWebhookSignature"/>: the check that a webhook body really came from Stripe.</summary>
public sealed class StripeWebhookSignatureTests
{
    /// <summary>A webhook secret used only by these tests.</summary>
    private const string Secret = "whsec_test_secret";

    /// <summary>The body every test signs.</summary>
    private const string Body = """{"id":"evt_1","type":"checkout.session.completed"}""";

    /// <summary>The instant the tests treat as now.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Builds the header Stripe would send for a body signed at a given time.</summary>
    /// <param name="body">The body that was signed.</param>
    /// <param name="signedAt">The signing time.</param>
    /// <param name="secret">The secret it was signed with.</param>
    /// <returns>The <c>Stripe-Signature</c> header value.</returns>
    internal static string HeaderFor(string body, DateTimeOffset signedAt, string secret = Secret)
    {
        var timestamp = signedAt.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var signature = Encoding.ASCII.GetString(StripeWebhookSignature.Sign(Encoding.UTF8.GetBytes(body), timestamp, secret));
        return $"t={timestamp},v1={signature}";
    }

    /// <summary>Runs the verification the way a caller would.</summary>
    /// <param name="body">The body received.</param>
    /// <param name="header">The header received.</param>
    /// <returns>The verdict.</returns>
    private static StripeSignatureVerdict Verify(string body, string? header)
    {
        return StripeWebhookSignature.Verify(Encoding.UTF8.GetBytes(body), header, Secret, Now, StripeWebhookSignature.DefaultTolerance);
    }

    /// <summary>The signed payload is exactly the timestamp, a dot and the body, keyed with the secret as UTF-8 text.</summary>
    [Fact]
    public void Sign_HashesTheTimestampDotBodyWithTheSecret()
    {
        var expected = Convert.ToHexString(
            System.Security.Cryptography.HMACSHA256.HashData(
                Encoding.UTF8.GetBytes("key"), Encoding.UTF8.GetBytes("1700000000.body"))).ToLowerInvariant();

        var signature = Encoding.ASCII.GetString(StripeWebhookSignature.Sign(Encoding.UTF8.GetBytes("body"), "1700000000", "key"));

        signature.Should().Be(expected).And.MatchRegex("^[0-9a-f]{64}$");
    }

    /// <summary>A body signed with the secret, a moment ago, is valid.</summary>
    [Fact]
    public void Verify_AcceptsAFreshSignedBody()
    {
        Verify(Body, HeaderFor(Body, Now.AddSeconds(-30))).Should().Be(StripeSignatureVerdict.Valid);
    }

    /// <summary>A header that also carries an older scheme value, or two v1 values, is valid when any v1 matches.</summary>
    [Fact]
    public void Verify_AcceptsWhenAnyV1SignatureMatches()
    {
        var good = HeaderFor(Body, Now);
        var timestamp = good.Split(',')[0];
        var signature = good.Split(',')[1];

        Verify(Body, $"{timestamp},v0=ignored,v1=deadbeef,{signature}").Should().Be(StripeSignatureVerdict.Valid);
    }

    /// <summary>No header, or a blank one, is reported as missing.</summary>
    /// <param name="header">The header received.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Verify_ReportsAMissingHeader(string? header)
    {
        Verify(Body, header).Should().Be(StripeSignatureVerdict.Missing);
    }

    /// <summary>A header without a numeric timestamp or without a v1 value is malformed.</summary>
    /// <param name="header">The header received.</param>
    [Theory]
    [InlineData("garbage")]
    [InlineData("t=abc,v1=00")]
    [InlineData("t=1700000000")]
    [InlineData("v1=00")]
    [InlineData("t=-5,v1=00")]
    public void Verify_ReportsAMalformedHeader(string header)
    {
        Verify(Body, header).Should().Be(StripeSignatureVerdict.Malformed);
    }

    /// <summary>A body altered after signing, and a body signed with another secret, both mismatch.</summary>
    [Fact]
    public void Verify_RejectsAnAlteredBodyOrAWrongSecret()
    {
        var header = HeaderFor(Body, Now);

        Verify(Body + " ", header).Should().Be(StripeSignatureVerdict.Mismatch);
        Verify(Body, HeaderFor(Body, Now, "whsec_other")).Should().Be(StripeSignatureVerdict.Mismatch);
    }

    /// <summary>A signature of the wrong length is a mismatch, not an error.</summary>
    [Fact]
    public void Verify_RejectsASignatureOfTheWrongLength()
    {
        Verify(Body, $"t={Now.ToUnixTimeSeconds()},v1=abcd").Should().Be(StripeSignatureVerdict.Mismatch);
    }

    /// <summary>A correct signature older than the tolerance is expired, and so is one dated in the future.</summary>
    [Fact]
    public void Verify_RejectsAReplayOutsideTheTolerance()
    {
        Verify(Body, HeaderFor(Body, Now.AddMinutes(-6))).Should().Be(StripeSignatureVerdict.Expired);
        Verify(Body, HeaderFor(Body, Now.AddMinutes(6))).Should().Be(StripeSignatureVerdict.Expired);
        Verify(Body, HeaderFor(Body, Now.AddMinutes(-4))).Should().Be(StripeSignatureVerdict.Valid);
    }

    /// <summary>An empty secret cannot verify anything, so it is refused outright.</summary>
    [Fact]
    public void Verify_RefusesAnEmptySecret()
    {
        var act = () => StripeWebhookSignature.Verify([], "t=1,v1=00", string.Empty, Now, StripeWebhookSignature.DefaultTolerance);

        act.Should().Throw<ArgumentException>();
    }
}
