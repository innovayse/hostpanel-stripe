namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>The result of checking a webhook's <c>Stripe-Signature</c> header against the webhook secret.</summary>
internal enum StripeSignatureVerdict
{
    /// <summary>The signature matches and the timestamp is within the tolerance: the body came from Stripe.</summary>
    Valid = 1,

    /// <summary>The request carried no signature header.</summary>
    Missing = 2,

    /// <summary>The header is not in the <c>t=...,v1=...</c> shape.</summary>
    Malformed = 3,

    /// <summary>No signature in the header matches the body: it was not signed with this secret, or was altered.</summary>
    Mismatch = 4,

    /// <summary>The signature matches but its timestamp is outside the tolerance, so it could be a replay.</summary>
    Expired = 5,
}
