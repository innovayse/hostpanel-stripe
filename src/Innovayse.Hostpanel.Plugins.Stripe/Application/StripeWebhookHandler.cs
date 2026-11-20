using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Verifies a Stripe webhook and reduces its event to a <see cref="StripeWebhookOutcome"/>. It reads nothing from a
/// body before the signature is valid, and it holds no state: the caller decides what to do with the outcome.
/// </summary>
/// <remarks>
/// <see cref="StripeWebhookEndpoint"/> calls it with the raw body and the <c>Stripe-Signature</c> header of a delivery
/// the host forwards to the callback route. Payments settle through <see cref="StripePaymentGateway.GetStatusAsync(string, CancellationToken)"/>,
/// which the host's reconciliation polls; this type only decides whether a delivery can be trusted and what it says.
/// </remarks>
internal sealed class StripeWebhookHandler
{
    /// <summary>The webhook signing secret.</summary>
    private readonly string _secret;

    /// <summary>Reads the payload of an event whose signature is valid.</summary>
    private readonly IStripeEventReader _reader;

    /// <summary>The clock the signature timestamp is compared with.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Initializes a new instance of the <see cref="StripeWebhookHandler"/> class.</summary>
    /// <param name="secret">The webhook signing secret (<c>whsec_...</c>).</param>
    /// <param name="reader">Reads the payload of a verified event.</param>
    /// <param name="clock">The clock; <see cref="TimeProvider.System"/> when null.</param>
    /// <exception cref="ArgumentException"><paramref name="secret"/> is null or empty: with no secret nothing can be verified.</exception>
    public StripeWebhookHandler(string secret, IStripeEventReader reader, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        ArgumentNullException.ThrowIfNull(reader);
        _secret = secret;
        _reader = reader;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Verifies a request and reads its event.</summary>
    /// <param name="body">The raw request body.</param>
    /// <param name="signatureHeader">The <c>Stripe-Signature</c> header value, or null.</param>
    /// <returns>The outcome; a request that is not verified yields <see cref="StripeEventKind.Ignored"/> and no payment data.</returns>
    public StripeWebhookOutcome Handle(ReadOnlySpan<byte> body, string? signatureHeader)
    {
        var verdict = StripeWebhookSignature.Verify(
            body, signatureHeader, _secret, _clock.GetUtcNow(), StripeWebhookSignature.DefaultTolerance);
        return verdict == StripeSignatureVerdict.Valid
            ? _reader.Read(body, verdict)
            : StripeWebhookOutcome.Refused(verdict);
    }
}
