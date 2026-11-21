using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The members of a Stripe payment method the plugin reads. Only a card and a SEPA bank account are stored and charged.
/// </summary>
/// <param name="Id">The payment method id (<c>pm_...</c>).</param>
/// <param name="CustomerId">The customer the method is attached to; null when it is attached to none.</param>
/// <param name="Type">What kind of method it is.</param>
/// <param name="Brand">Stripe's card brand word; null for a method that is not a card.</param>
/// <param name="Last4">The last four digits as Stripe reports them; null for a method that has none.</param>
/// <param name="ExpiryMonth">The expiry month (1 to 12); 0 for a method that does not expire.</param>
/// <param name="ExpiryYear">The four digit expiry year; 0 for a method that does not expire.</param>
internal sealed record StripePaymentMethod(
    string Id,
    string? CustomerId,
    StripePaymentMethodType Type,
    string? Brand,
    string? Last4,
    int ExpiryMonth,
    int ExpiryYear);
