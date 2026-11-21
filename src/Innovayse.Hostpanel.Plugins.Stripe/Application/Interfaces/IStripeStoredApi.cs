using Innovayse.Hostpanel.Plugins.Stripe.Domain;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;

/// <summary>
/// The port to the Stripe calls behind stored credentials: customers, saved cards and charges of a saved card. The use
/// cases depend on this contract only; the HTTP client in Infrastructure implements it. Every id a method takes goes
/// into a request path or a query, so a value of the wrong shape is refused before a request is made.
/// </summary>
internal interface IStripeStoredApi
{
    /// <summary>Searches for the customers stored under a client reference.</summary>
    /// <param name="clientReference">
    /// The host's client reference, which must be a usable one (see <see cref="StripeIds"/>).
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// The customers Stripe found; the caller checks each one's reference, since a search is eventually consistent.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="clientReference"/> is not a usable client reference.
    /// </exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<IReadOnlyList<StripeCustomer>> SearchCustomersAsync(string clientReference, CancellationToken ct);

    /// <summary>Creates a customer.</summary>
    /// <param name="instruction">What to create.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The customer Stripe created, or the first one when the key was used before.</returns>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripeCustomer> CreateCustomerAsync(StripeCustomerInstruction instruction, CancellationToken ct);

    /// <summary>Reads a customer.</summary>
    /// <param name="customerId">The customer id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The customer.</returns>
    /// <exception cref="ArgumentException"><paramref name="customerId"/> is not a customer id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripeCustomer> GetCustomerAsync(string customerId, CancellationToken ct);

    /// <summary>Makes a payment method the customer's default.</summary>
    /// <param name="customerId">The customer id.</param>
    /// <param name="methodId">
    /// The payment method id, which Stripe refuses unless it is attached to the customer.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The customer as Stripe now holds it.</returns>
    /// <exception cref="ArgumentException">An id has the wrong shape.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripeCustomer> SetDefaultMethodAsync(string customerId, string methodId, CancellationToken ct);

    /// <summary>Opens a page on which the payer saves a card for later charges.</summary>
    /// <param name="instruction">What to open.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session Stripe created.</returns>
    /// <exception cref="ArgumentException">The customer id has the wrong shape.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripeSetupSession> CreateSetupSessionAsync(StripeSetupInstruction instruction, CancellationToken ct);

    /// <summary>Reads a setup session with the card its SetupIntent stored.</summary>
    /// <param name="sessionId">The session id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session.</returns>
    /// <exception cref="ArgumentException"><paramref name="sessionId"/> is not a Checkout Session id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripeSetupSession> GetSetupSessionAsync(string sessionId, CancellationToken ct);

    /// <summary>Reads a payment method.</summary>
    /// <param name="methodId">The payment method id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The payment method.</returns>
    /// <exception cref="ArgumentException"><paramref name="methodId"/> is not a payment method id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripePaymentMethod> GetPaymentMethodAsync(string methodId, CancellationToken ct);

    /// <summary>Lists the saved methods attached to a customer: its cards and its SEPA bank accounts.</summary>
    /// <param name="customerId">The customer id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The first hundred methods of each storable type, which is far more than a customer holds.</returns>
    /// <exception cref="ArgumentException"><paramref name="customerId"/> is not a customer id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<IReadOnlyList<StripePaymentMethod>> ListPaymentMethodsAsync(string customerId, CancellationToken ct);

    /// <summary>Detaches a payment method from its customer.</summary>
    /// <param name="methodId">The payment method id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The payment method as Stripe now holds it.</returns>
    /// <exception cref="ArgumentException"><paramref name="methodId"/> is not a payment method id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripePaymentMethod> DetachPaymentMethodAsync(string methodId, CancellationToken ct);

    /// <summary>
    /// Lists the newest hundred PaymentIntents of a customer. A list is read at once, unlike a search, so an intent
    /// made a moment ago is in it.
    /// </summary>
    /// <param name="customerId">The customer id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The page, newest first; <c>HasMore</c> tells whether the customer has older intents.</returns>
    /// <exception cref="ArgumentException"><paramref name="customerId"/> is not a customer id.</exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripePaymentIntentPage> ListPaymentIntentsAsync(string customerId, CancellationToken ct);

    /// <summary>
    /// Searches a customer's PaymentIntents for the one that carries a host key in its metadata. Stripe documents a
    /// search as behind writes by under a minute normally and up to an hour in an outage, and as unavailable to
    /// businesses in India, so it is used for intents older than the ones a list returns.
    /// </summary>
    /// <param name="customerId">The customer id.</param>
    /// <param name="chargeKey">The host's key, which must need no escaping in a search query.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// The intents Stripe found; the caller checks each key exactly, since a search ignores case. <c>HasMore</c> tells
    /// whether Stripe holds more matches than it returned.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="customerId"/> is not a customer id, or <paramref name="chargeKey"/> is not a searchable key.
    /// </exception>
    /// <exception cref="StripeApiException">Stripe answered with an error status or something unusable.</exception>
    Task<StripePaymentIntentPage> SearchPaymentIntentsAsync(string customerId, string chargeKey, CancellationToken ct);

    /// <summary>
    /// Creates a PaymentIntent and confirms it off session. A card that was declined or needs the payer to authenticate
    /// is an answer, not an exception: the intent comes back with the reason.
    /// </summary>
    /// <param name="instruction">What to charge.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The intent, whatever it ended as.</returns>
    /// <exception cref="ArgumentException">An id has the wrong shape.</exception>
    /// <exception cref="StripeApiException">
    /// Stripe refused for a reason other than the card, or the call got no usable answer, so it is unknown whether
    /// money moved.
    /// </exception>
    Task<StripePaymentIntent> CreatePaymentIntentAsync(StripeIntentInstruction instruction, CancellationToken ct);

    /// <summary>
    /// Confirms a PaymentIntent again with the payer present, so Stripe names the page to authenticate on.
    /// </summary>
    /// <param name="instruction">What to confirm.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The intent, whatever it ended as.</returns>
    /// <exception cref="ArgumentException">An id has the wrong shape.</exception>
    /// <exception cref="StripeApiException">
    /// Stripe refused for a reason other than the card, or the call got no usable answer.
    /// </exception>
    Task<StripePaymentIntent> ConfirmPaymentIntentAsync(StripeConfirmInstruction instruction, CancellationToken ct);
}
