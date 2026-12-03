using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>The members of a Stripe refund the plugin reads.</summary>
/// <param name="Id">The refund id (<c>re_...</c>); the plugin hands it to the host as the gateway reference of the refund.</param>
/// <param name="Status">Where the refund stands.</param>
internal sealed record StripeRefund(string Id, StripeRefundStatus Status);
