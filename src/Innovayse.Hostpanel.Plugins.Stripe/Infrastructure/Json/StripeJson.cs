using System.Text.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Null-safe readers for the members of a Stripe JSON object, so a missing or differently typed member reads as absent.</summary>
internal static class StripeJson
{
    /// <summary>Reads the <c>id</c> member of an object that must have one.</summary>
    /// <param name="element">The object to read from.</param>
    /// <returns>The id.</returns>
    /// <exception cref="JsonException">
    /// The object has no string <c>id</c>, so it is not the object the call promises.
    /// </exception>
    public static string RequiredId(JsonElement element)
    {
        return String(element, StripeFields.Id) ?? throw new JsonException("The Stripe response has no id.");
    }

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

    /// <summary>Reads an array member.</summary>
    /// <param name="element">The object to read from.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The array, or a default (undefined) element when the member is absent or not an array.</returns>
    public static JsonElement Array(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Array
                ? value
                : default;
    }

    /// <summary>Reads every item of an array member with a reader.</summary>
    /// <typeparam name="T">What the reader produces.</typeparam>
    /// <param name="element">The object to read from.</param>
    /// <param name="name">The member name.</param>
    /// <param name="reader">Reads one item.</param>
    /// <returns>What the reader produced for each item, in order.</returns>
    /// <exception cref="JsonException">The member is absent or not an array, or the reader refused an item.</exception>
    public static IReadOnlyList<T> Items<T>(JsonElement element, string name, Func<JsonElement, T> reader)
    {
        var array = Array(element, name);
        if (array.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException($"The Stripe response has no {name} array.");
        }

        return array.EnumerateArray().Select(reader).ToList();
    }

    /// <summary>Reads a boolean member.</summary>
    /// <param name="element">The object to read from.</param>
    /// <param name="name">The member name.</param>
    /// <returns><see langword="true"/> only when the member is the JSON value true.</returns>
    public static bool Bool(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.True;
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
