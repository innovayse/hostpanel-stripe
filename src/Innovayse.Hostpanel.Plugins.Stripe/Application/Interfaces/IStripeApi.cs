using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;

/// <summary>
/// The port to the few Stripe calls the plugin makes. The gateway use cases depend on this contract only; the
/// HTTP client in Infrastructure implements it.
/// </summary>
internal interface IStripeApi
{
    /// <summary>Opens a Checkout Session.</summary>
    /// <param name="instruction">What to open.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session Stripe created.</returns>
    /// <exception cref="StripeApiException">Stripe answered with an error status.</exception>
    Task<StripeCheckoutSession> CreateCheckoutSessionAsync(StripeCheckoutInstruction instruction, CancellationToken ct);

    /// <summary>Reads a Checkout Session by id.</summary>
    /// <param name="sessionId">The session id, which must have the <c>cs_</c> shape so it cannot alter the request path.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session.</returns>
    /// <exception cref="ArgumentException"><paramref name="sessionId"/> is not a Checkout Session id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status.</exception>
    Task<StripeCheckoutSession> GetCheckoutSessionAsync(string sessionId, CancellationToken ct);

    /// <summary>Expires an open Checkout Session, so the payer can no longer pay through it.</summary>
    /// <param name="sessionId">The session id, which must have the <c>cs_</c> shape so it cannot alter the request path.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session as Stripe now holds it, expired.</returns>
    /// <exception cref="ArgumentException"><paramref name="sessionId"/> is not a Checkout Session id.</exception>
    /// <exception cref="StripeApiException">Stripe refused: the session is not open any more, or the call failed.</exception>
    Task<StripeCheckoutSession> ExpireCheckoutSessionAsync(string sessionId, CancellationToken ct);

    /// <summary>Refunds a payment.</summary>
    /// <param name="instruction">What to refund.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The refund Stripe created, with its id (<c>re_...</c>) and where it stands.</returns>
    /// <exception cref="StripeApiException">Stripe answered with an error status.</exception>
    Task<StripeRefund> CreateRefundAsync(StripeRefundInstruction instruction, CancellationToken ct);

    /// <summary>Reads a refund by id, which changes nothing at Stripe.</summary>
    /// <param name="refundId">The refund id, which must have the <c>re_</c> shape so it cannot alter the request path.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The refund.</returns>
    /// <exception cref="ArgumentException"><paramref name="refundId"/> is not a refund id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status.</exception>
    Task<StripeRefund> GetRefundAsync(string refundId, CancellationToken ct);

    /// <summary>Finds the Checkout Session a payment intent was made for.</summary>
    /// <param name="paymentIntentId">The payment intent id, which must have the <c>pi_</c> shape so it cannot alter the query.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session id, or <see langword="null"/> when no session was made for the intent, as with a charge of a saved method.</returns>
    /// <exception cref="ArgumentException"><paramref name="paymentIntentId"/> is not a payment intent id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status.</exception>
    Task<string?> FindCheckoutSessionIdAsync(string paymentIntentId, CancellationToken ct);

    /// <summary>Reads the account the secret key belongs to, which proves the key works and tells whether the account takes payments.</summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The account.</returns>
    /// <exception cref="StripeApiException">Stripe refused the key, or the call failed.</exception>
    Task<StripeAccount> GetAccountAsync(CancellationToken ct);
}
