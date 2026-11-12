using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads Stripe's PaymentIntent JSON into the domain's <see cref="StripePaymentIntent"/>.</summary>
internal static class StripePaymentIntentReader
{
    /// <summary>Stripe's <c>status</c> text for an intent without a usable method.</summary>
    private const string RequiresPaymentMethodText = "requires_payment_method";

    /// <summary>Stripe's <c>status</c> text for an intent waiting to be confirmed.</summary>
    private const string RequiresConfirmationText = "requires_confirmation";

    /// <summary>Stripe's <c>status</c> text for an intent waiting for the payer.</summary>
    private const string RequiresActionText = "requires_action";

    /// <summary>Stripe's <c>status</c> text for an intent Stripe has not settled.</summary>
    private const string ProcessingText = "processing";

    /// <summary>Stripe's <c>status</c> text for an authorised intent that is not captured.</summary>
    private const string RequiresCaptureText = "requires_capture";

    /// <summary>Stripe's <c>status</c> text for a cancelled intent.</summary>
    private const string CanceledText = "canceled";

    /// <summary>Stripe's <c>status</c> text for an intent that took the money or stored the method.</summary>
    private const string SucceededText = "succeeded";

    /// <summary>Reads an intent out of a Stripe response body.</summary>
    /// <param name="element">The PaymentIntent object.</param>
    /// <param name="error">
    /// The <c>error</c> object of a refused call that carried the intent; when it is absent the intent's own
    /// <c>last_payment_error</c> is read instead.
    /// </param>
    /// <returns>The intent.</returns>
    /// <exception cref="JsonException">The object has no <c>id</c>, so it is not an intent.</exception>
    public static StripePaymentIntent FromJson(JsonElement element, JsonElement error = default)
    {
        var id = StripeJson.RequiredId(element);
        var ownError = StripeJson.Object(element, StripeFields.LastPaymentError);
        var failure = error.ValueKind == JsonValueKind.Object ? error : ownError;
        var code = StripeErrorCodes.Read(StripeJson.String(failure, StripeFields.Code));
        var declineCode = StripeErrorCodes.Read(StripeJson.String(failure, StripeFields.DeclineCode));
        var reason = failure.ValueKind == JsonValueKind.Object
            ? StripeRefusalCodes.Classify(code, declineCode)
            : StripePaymentError.None;
        var redirect = StripeJson.Object(
            StripeJson.Object(element, StripeFields.NextAction), StripeFields.RedirectToUrl);
        return new StripePaymentIntent(
            id,
            ParseStatus(StripeJson.String(element, StripeFields.Status)),
            StripeJson.Long(element, StripeFields.AmountReceived),
            StripeJson.String(element, StripeFields.Currency),
            StripeJson.String(element, StripeFields.Customer),
            StripeJson.String(StripeJson.Object(element, StripeFields.Metadata), StripeFields.ChargeKeyMeta),
            reason,
            code,
            StripeJson.String(redirect, StripeFields.Url));
    }

    /// <summary>
    /// Reads a page of intents out of a list answer or a search answer, which share <c>data</c> and <c>has_more</c>.
    /// </summary>
    /// <param name="element">The list object or the search result.</param>
    /// <returns>The page.</returns>
    /// <exception cref="JsonException">The object has no <c>data</c> array, or an item is not an intent.</exception>
    public static StripePaymentIntentPage PageFromJson(JsonElement element)
    {
        var items = StripeJson.Items(element, StripeFields.Data, item => FromJson(item));
        return new StripePaymentIntentPage(items, StripeJson.Bool(element, StripeFields.HasMore));
    }

    /// <summary>Maps Stripe's intent <c>status</c> text to the enum.</summary>
    /// <param name="value">The text, or null.</param>
    /// <returns>The state, or <see cref="StripeIntentStatus.Unknown"/>.</returns>
    internal static StripeIntentStatus ParseStatus(string? value) => value switch
    {
        RequiresPaymentMethodText => StripeIntentStatus.RequiresPaymentMethod,
        RequiresConfirmationText => StripeIntentStatus.RequiresConfirmation,
        RequiresActionText => StripeIntentStatus.RequiresAction,
        ProcessingText => StripeIntentStatus.Processing,
        RequiresCaptureText => StripeIntentStatus.RequiresCapture,
        CanceledText => StripeIntentStatus.Canceled,
        SucceededText => StripeIntentStatus.Succeeded,
        _ => StripeIntentStatus.Unknown,
    };
}
