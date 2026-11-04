using System.Text.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Null-safe readers for the members of a Stripe JSON object, so a missing or differently typed member reads as absent.</summary>
internal static class StripeJson
{
    /// <summary>Reads a string member.</summary>
    /// <param name="element">The object to read from.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The string, or <see langword="null"/> when the member is absent, null or not a string.</returns>
    public static string? String(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }

    /// <summary>Reads an integer member.</summary>
    /// <param name="element">The object to read from.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The number, or <see langword="null"/> when the member is absent, null or not an integer.</returns>
    public static long? Long(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var number)
                ? number
                : null;
    }

    /// <summary>Reads an object member.</summary>
    /// <param name="element">The object to read from.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The nested object, or a default (undefined) element when the member is absent or not an object.</returns>
    public static JsonElement Object(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Object
                ? value
                : default;
    }
}
