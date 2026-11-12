namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// What the plugin asks Stripe for when an off session charge needs the payer to authenticate: the same intent is
/// confirmed again with the payer present, which makes Stripe answer with the page the payer authenticates on.
/// </summary>
/// <param name="IntentId">The PaymentIntent the off session attempt left waiting for authentication.</param>
/// <param name="MethodId">The saved card to confirm it with.</param>
/// <param name="ReturnUrl">The absolute https address Stripe sends the payer back to after authenticating.</param>
/// <param name="IdempotencyKey">Makes a repeated confirmation answer the first one.</param>
internal sealed record StripeConfirmInstruction(
    string IntentId, string MethodId, string ReturnUrl, string IdempotencyKey);
