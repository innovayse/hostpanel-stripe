using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>
/// Reads Stripe's Checkout Session JSON, in setup mode, into the domain's <see cref="StripeSetupSession"/>.
/// </summary>
internal static class StripeSetupSessionReader
{
    /// <summary>Reads a session out of a Stripe response body.</summary>
    /// <param name="element">
    /// The session object. When it carries the SetupIntent with its payment method expanded, the stored method is read
    /// too.
    /// </param>
    /// <returns>The session.</returns>
    /// <exception cref="JsonException">The object has no <c>id</c>, or its stored method is malformed.</exception>
    public static StripeSetupSession FromJson(JsonElement element)
    {
        var id = StripeJson.RequiredId(element);
        var setup = StripeJson.Object(element, StripeFields.SetupIntent);
        var method = StripeJson.Object(setup, StripeFields.PaymentMethod);
        return new StripeSetupSession(
            id,
            StripeJson.String(element, StripeFields.Url),
            StripeCheckoutSessionReader.ParseStatus(StripeJson.String(element, StripeFields.Status)),
            StripeJson.String(element, StripeFields.Customer),
            StripePaymentIntentReader.ParseStatus(StripeJson.String(setup, StripeFields.Status)),
            method.ValueKind == JsonValueKind.Object ? StripePaymentMethodReader.FromJson(method) : null);
    }
}
