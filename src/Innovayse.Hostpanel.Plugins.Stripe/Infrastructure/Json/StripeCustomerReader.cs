using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads Stripe's customer JSON into the domain's <see cref="StripeCustomer"/>.</summary>
internal static class StripeCustomerReader
{
    /// <summary>Reads a customer out of a Stripe response body.</summary>
    /// <param name="element">The customer object.</param>
    /// <returns>The customer.</returns>
    /// <exception cref="JsonException">The object has no <c>id</c>, so it is not a customer.</exception>
    public static StripeCustomer FromJson(JsonElement element)
    {
        var id = StripeJson.RequiredId(element);
        var metadata = StripeJson.Object(element, StripeFields.Metadata);
        var settings = StripeJson.Object(element, StripeFields.InvoiceSettings);
        return new StripeCustomer(
            id,
            StripeJson.String(metadata, StripeFields.ClientReferenceMeta),
            StripeJson.String(settings, StripeFields.DefaultPaymentMethod),
            StripeJson.Long(element, StripeFields.Created) ?? 0);
    }

    /// <summary>Reads the customers of a search or list answer.</summary>
    /// <param name="element">The list object.</param>
    /// <returns>The customers, in the order Stripe sent them.</returns>
    /// <exception cref="JsonException">The object has no <c>data</c> array, or an item is not a customer.</exception>
    public static IReadOnlyList<StripeCustomer> ListFromJson(JsonElement element)
    {
        return StripeJson.Items(element, StripeFields.Data, FromJson);
    }
}
