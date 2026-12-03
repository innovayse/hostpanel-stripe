namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The error of the last payment attempt on a session, reduced to the two machine words Stripe sends. Neither is ever
/// text taken from Stripe's answer: <see cref="StripeErrorCodes.Read"/> keeps a word only when it is a plain code.
/// </summary>
/// <param name="Code">Stripe's <c>code</c> of the error, or null.</param>
/// <param name="DeclineCode">The issuer's <c>decline_code</c> inside a declined card, or null.</param>
internal sealed record StripeAttemptFailure(string? Code, string? DeclineCode);
