using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Finds a payment method on behalf of a customer. A method id arrives from the host's own record or from an import,
/// so it is never trusted to belong to the customer it is used with: acting on a method of another customer would
/// charge, change or detach somebody else's card.
/// </summary>
internal static class StripeAttachedMethod
{
    /// <summary>Reads a payment method and keeps it only when it is attached to the customer.</summary>
    /// <param name="api">The Stripe calls.</param>
    /// <param name="customerId">The customer the method must be attached to.</param>
    /// <param name="methodId">The payment method id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// The method, or null when Stripe does not know it, it is attached to no customer, or to another one.
    /// </returns>
    /// <exception cref="StripeApiException">
    /// Stripe failed for another reason, or answered about another method.
    /// </exception>
    public static async Task<StripePaymentMethod?> FindAsync(
        IStripeStoredApi api, string customerId, string methodId, CancellationToken ct)
    {
        StripePaymentMethod method;
        try
        {
            method = await api.GetPaymentMethodAsync(methodId, ct);
        }
        catch (StripeApiException ex) when (ex.IsMissingResource)
        {
            return null;
        }

        if (!string.Equals(method.Id, methodId, StringComparison.Ordinal))
        {
            throw StripeApiException.InvalidResponse();
        }

        return string.Equals(method.CustomerId, customerId, StringComparison.Ordinal) ? method : null;
    }
}
