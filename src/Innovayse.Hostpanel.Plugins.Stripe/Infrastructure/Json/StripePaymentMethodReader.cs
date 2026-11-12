using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads Stripe's payment method JSON into the domain's <see cref="StripePaymentMethod"/>.</summary>
internal static class StripePaymentMethodReader
{
    /// <summary>Stripe's <c>type</c> text for a card.</summary>
    private const string CardText = "card";

    /// <summary>Reads a payment method out of a Stripe response body.</summary>
    /// <param name="element">The payment method object.</param>
    /// <returns>The payment method.</returns>
    /// <exception cref="JsonException">
    /// The object has no <c>id</c>, or it is a card without an expiry that can be one.
    /// </exception>
    public static StripePaymentMethod FromJson(JsonElement element)
    {
        var id = StripeJson.RequiredId(element);
        var customerId = StripeJson.String(element, StripeFields.Customer);
        if (!string.Equals(StripeJson.String(element, StripeFields.Type), CardText, StringComparison.Ordinal))
        {
            return new StripePaymentMethod(id, customerId, false, null, null, 0, 0);
        }

        var card = StripeJson.Object(element, StripeFields.Card);
        if (StripeJson.Long(card, StripeFields.ExpMonth) is not { } month
            || StripeJson.Long(card, StripeFields.ExpYear) is not { } year
            || !StripeCardDisplay.IsExpiry(month, year))
        {
            throw new JsonException("The Stripe card has no usable expiry.");
        }

        return new StripePaymentMethod(
            id,
            customerId,
            true,
            StripeJson.String(card, StripeFields.Brand),
            StripeJson.String(card, StripeFields.Last4),
            (int)month,
            (int)year);
    }
}
