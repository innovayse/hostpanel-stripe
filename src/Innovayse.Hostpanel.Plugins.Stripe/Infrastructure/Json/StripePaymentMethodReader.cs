using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads Stripe's payment method JSON into the domain's <see cref="StripePaymentMethod"/>.</summary>
internal static class StripePaymentMethodReader
{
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
        var type = StripeMethodTypes.Parse(StripeJson.String(element, StripeFields.Type));
        return type switch
        {
            StripePaymentMethodType.Card => ReadCard(element, id, customerId),
            StripePaymentMethodType.SepaDebit => new StripePaymentMethod(
                id,
                customerId,
                type,
                null,
                StripeJson.String(StripeJson.Object(element, StripeFields.SepaDebit), StripeFields.Last4),
                0,
                0),
            _ => new StripePaymentMethod(id, customerId, type, null, null, 0, 0),
        };
    }

    /// <summary>Reads the card members of a payment method.</summary>
    /// <param name="element">The payment method object.</param>
    /// <param name="id">The payment method id.</param>
    /// <param name="customerId">The customer it is attached to, or null.</param>
    /// <returns>The card.</returns>
    /// <exception cref="JsonException">The card has no expiry that can be one.</exception>
    private static StripePaymentMethod ReadCard(JsonElement element, string id, string? customerId)
    {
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
            StripePaymentMethodType.Card,
            StripeJson.String(card, StripeFields.Brand),
            StripeJson.String(card, StripeFields.Last4),
            (int)month,
            (int)year);
    }
}
