using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;

/// <summary>The port that reads the payload of a webhook whose signature has already been verified.</summary>
internal interface IStripeEventReader
{
    /// <summary>Reduces a verified webhook body to an outcome.</summary>
    /// <param name="body">The raw request body; its signature was verified by the caller.</param>
    /// <param name="verdict">The verified verdict, carried into the outcome.</param>
    /// <returns>The outcome; a body that is not JSON, or an event the plugin does not act on, yields <see cref="StripeEventKind.Ignored"/>.</returns>
    StripeWebhookOutcome Read(ReadOnlySpan<byte> body, StripeSignatureVerdict verdict);
}
