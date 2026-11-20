using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads Stripe's account JSON into the domain's <see cref="StripeAccount"/>.</summary>
internal static class StripeAccountReader
{
    /// <summary>Reads an account out of a Stripe response body.</summary>
    /// <param name="element">The response object.</param>
    /// <returns>The account.</returns>
    /// <exception cref="JsonException">The object has no <c>id</c>, so it is not an account.</exception>
    public static StripeAccount FromJson(JsonElement element)
    {
        return new StripeAccount(StripeJson.RequiredId(element), StripeJson.Bool(element, StripeFields.ChargesEnabled));
    }
}
