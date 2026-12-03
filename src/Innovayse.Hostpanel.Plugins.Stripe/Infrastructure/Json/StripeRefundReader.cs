using System.Text.Json;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>Reads Stripe's refund JSON into the domain's <see cref="StripeRefund"/>.</summary>
internal static class StripeRefundReader
{
    /// <summary>Stripe's <c>status</c> text for a refund that is on its way.</summary>
    private const string PendingText = "pending";

    /// <summary>Stripe's <c>status</c> text for a refund that waits for the payer's bank details.</summary>
    private const string RequiresActionText = "requires_action";

    /// <summary>Stripe's <c>status</c> text for a refund that went through.</summary>
    private const string SucceededText = "succeeded";

    /// <summary>Stripe's <c>status</c> text for a refund that failed.</summary>
    private const string FailedText = "failed";

    /// <summary>Stripe's <c>status</c> text for a cancelled refund.</summary>
    private const string CanceledText = "canceled";

    /// <summary>Reads a refund out of a Stripe response body.</summary>
    /// <param name="element">The refund object.</param>
    /// <returns>The refund.</returns>
    /// <exception cref="JsonException">The object has no <c>id</c>, so it is not a refund.</exception>
    public static StripeRefund FromJson(JsonElement element)
    {
        return new StripeRefund(
            StripeJson.RequiredId(element), ParseStatus(StripeJson.String(element, StripeFields.Status)));
    }

    /// <summary>Maps Stripe's refund <c>status</c> text to the enum.</summary>
    /// <param name="value">The text, or null.</param>
    /// <returns>The state, or <see cref="StripeRefundStatus.Unknown"/>.</returns>
    internal static StripeRefundStatus ParseStatus(string? value) => value switch
    {
        PendingText => StripeRefundStatus.Pending,
        RequiresActionText => StripeRefundStatus.RequiresAction,
        SucceededText => StripeRefundStatus.Succeeded,
        FailedText => StripeRefundStatus.Failed,
        CanceledText => StripeRefundStatus.Canceled,
        _ => StripeRefundStatus.Unknown,
    };
}
