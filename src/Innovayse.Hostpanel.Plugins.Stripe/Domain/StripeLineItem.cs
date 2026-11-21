namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>One line of a Checkout Session, already in Stripe's units and limits.</summary>
/// <param name="Name">The product name shown on the line, cut to the length Stripe accepts.</param>
/// <param name="UnitAmount">The price of one unit in Stripe's units for the session's currency; above zero.</param>
/// <param name="Quantity">How many units, a whole number of at least one.</param>
internal sealed record StripeLineItem(string Name, long UnitAmount, long Quantity);
