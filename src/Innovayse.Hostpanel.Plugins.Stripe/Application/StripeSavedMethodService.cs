using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// The use cases that keep a client's cards at Stripe: finding or creating the customer, saving a card, listing,
/// choosing the default and removing. A card is saved on a Stripe Checkout page in setup mode, so the payer types the
/// number on Stripe's page and it never passes through the plugin or the host. The plugin only handles ids and the
/// display members Stripe returns.
/// </summary>
internal sealed class StripeSavedMethodService
{
    /// <summary>The longest e-mail address Stripe accepts on a customer.</summary>
    private const int MaxEmailLength = 512;

    /// <summary>The longest name Stripe accepts on a customer.</summary>
    private const int MaxNameLength = 256;

    /// <summary>The answer for a session that stored nothing: abandoned, expired, unknown or refused.</summary>
    private static readonly SavedMethodResult NotSaved = new(false, null);

    /// <summary>The Stripe calls.</summary>
    private readonly IStripeStoredApi _api;

    /// <summary>
    /// Structured logger; it never receives a secret, a card detail or text taken from Stripe's answer.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StripeSavedMethodService"/> class.</summary>
    /// <param name="api">The Stripe calls.</param>
    /// <param name="logger">Structured logger.</param>
    public StripeSavedMethodService(IStripeStoredApi api, ILogger logger)
    {
        _api = api;
        _logger = logger;
    }

    /// <summary>Finds the customer stored under a client reference, or creates it.</summary>
    /// <param name="context">The host's client reference and optional contact details.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The Stripe customer id.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The client reference is not one the plugin can look a customer up by.
    /// </exception>
    /// <exception cref="StripeApiException">Stripe failed, so it is unknown whether the customer exists.</exception>
    public async Task<CredentialCustomerResult> EnsureCustomerAsync(
        CredentialCustomerContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var reference = context.ClientReference;
        if (!StripeIds.IsClientReference(reference))
        {
            throw new ArgumentException(
                "The client reference has a shape the plugin cannot look a customer up by.", nameof(context));
        }

        // A search is eventually consistent, so it is only the first line: the create call below carries a key that
        // makes a retry within a day answer the same customer even while the search does not show it yet.
        var found = (await _api.SearchCustomersAsync(reference, ct))
            .Where(customer => StripeIds.IsCustomer(customer.Id)
                && string.Equals(customer.ClientReference, reference, StringComparison.Ordinal))
            .OrderBy(customer => customer.Created)
            .FirstOrDefault();
        if (found is not null)
        {
            return new CredentialCustomerResult(found.Id);
        }

        var email = StripeText.Clean(context.Email, MaxEmailLength);
        var name = StripeText.Clean(context.Name, MaxNameLength);
        var key = StripeIdempotency.CustomerKey(reference, email, name);
        var created = await _api.CreateCustomerAsync(new StripeCustomerInstruction(reference, email, name, key), ct);
        if (!StripeIds.IsCustomer(created.Id)
            || !string.Equals(created.ClientReference, reference, StringComparison.Ordinal))
        {
            throw StripeApiException.InvalidResponse();
        }

        _logger.LogInformation("Created Stripe customer {CustomerId}", created.Id);
        return new CredentialCustomerResult(created.Id);
    }

    /// <summary>Opens the Stripe page on which the payer saves a card.</summary>
    /// <param name="context">The customer and the absolute return address.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The session, in redirect mode, with the page the payer is sent to.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The customer is not a Stripe customer id, or the return address is not https.
    /// </exception>
    /// <exception cref="StripeApiException">Stripe failed, or opened a session without a usable page.</exception>
    public async Task<SaveMethodSession> BeginSaveMethodAsync(SaveMethodContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        RequireCustomer(context.CustomerRef, nameof(context));

        // https only: the payer is sent back to this address carrying the order, so it must not travel in clear.
        if (!StripeUrls.IsHttps(context.ReturnUrl))
        {
            throw new ArgumentException("The return URL must be an absolute https address.", nameof(context));
        }

        var session = await _api.CreateSetupSessionAsync(
            new StripeSetupInstruction(context.CustomerRef, context.ReturnUrl), ct);
        if (!StripeIds.IsCheckoutSession(session.Id) || !StripeUrls.IsHttps(session.Url))
        {
            throw StripeApiException.InvalidResponse();
        }

        _logger.LogInformation(
            "Opened Stripe setup session {SessionId} for customer {CustomerId}", session.Id, context.CustomerRef);
        return new SaveMethodSession(session.Id, SaveMethodMode.Redirect, null, session.Url);
    }

    /// <summary>
    /// Reads what a setup session stored. It only reads, so every call for one session answers the same method and
    /// nothing is stored twice.
    /// </summary>
    /// <param name="sessionId">The session id from <see cref="BeginSaveMethodAsync"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// The stored card; not saved for a session the payer abandoned, one that expired, one Stripe does not know and one
    /// that stored something other than a card attached to the session's customer.
    /// </returns>
    /// <exception cref="StripeApiException">Stripe failed, so it is unknown what the session stored.</exception>
    public async Task<SavedMethodResult> CompleteSaveMethodAsync(string sessionId, CancellationToken ct)
    {
        if (!StripeIds.IsCheckoutSession(sessionId))
        {
            _logger.LogWarning("A save session id of the wrong shape was asked about");
            return NotSaved;
        }

        StripeSetupSession session;
        try
        {
            session = await _api.GetSetupSessionAsync(sessionId, ct);
        }
        catch (StripeApiException ex) when (ex.IsMissingResource)
        {
            _logger.LogWarning("Stripe does not know setup session {SessionId}", sessionId);
            return NotSaved;
        }

        if (!string.Equals(session.Id, sessionId, StringComparison.Ordinal))
        {
            throw StripeApiException.InvalidResponse();
        }

        if (session.Status != StripeCheckoutStatus.Complete || session.SetupStatus != StripeIntentStatus.Succeeded)
        {
            return NotSaved;
        }

        if (session.CustomerId is not { } customerId
            || !StripeIds.IsCustomer(customerId)
            || session.Method is not { } method)
        {
            throw StripeApiException.InvalidResponse();
        }

        if (!method.IsCard || !string.Equals(method.CustomerId, customerId, StringComparison.Ordinal))
        {
            _logger.LogWarning("Stripe setup session {SessionId} stored no card attached to its customer", sessionId);
            return NotSaved;
        }

        var customer = await _api.GetCustomerAsync(customerId, ct);
        return new SavedMethodResult(true, ToSavedMethod(method, customer.DefaultMethodId));
    }

    /// <summary>Lists the cards of a customer, live from Stripe.</summary>
    /// <param name="customerRef">The Stripe customer id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The cards, the customer's default one flagged.</returns>
    /// <exception cref="ArgumentException"><paramref name="customerRef"/> is not a Stripe customer id.</exception>
    /// <exception cref="StripeApiException">
    /// Stripe failed, or listed a method that is not a card of this customer.
    /// </exception>
    public async Task<IReadOnlyList<SavedMethod>> ListMethodsAsync(string customerRef, CancellationToken ct)
    {
        RequireCustomer(customerRef, nameof(customerRef));
        var customer = await _api.GetCustomerAsync(customerRef, ct);
        if (!string.Equals(customer.Id, customerRef, StringComparison.Ordinal))
        {
            throw StripeApiException.InvalidResponse();
        }

        var methods = await _api.ListPaymentMethodsAsync(customerRef, ct);
        var foreign = methods.Any(
            method => !method.IsCard || !string.Equals(method.CustomerId, customerRef, StringComparison.Ordinal));
        if (foreign)
        {
            throw StripeApiException.InvalidResponse();
        }

        return methods.Select(method => ToSavedMethod(method, customer.DefaultMethodId)).ToList();
    }

    /// <summary>Makes a saved card the customer's default.</summary>
    /// <param name="customerRef">The Stripe customer id.</param>
    /// <param name="methodRef">The payment method id, which must be a card attached to the customer.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A task that completes when the default is set.</returns>
    /// <exception cref="ArgumentException">
    /// An id has the wrong shape, or the method is not a card attached to the customer.
    /// </exception>
    /// <exception cref="StripeApiException">Stripe failed, or did not confirm the new default.</exception>
    public async Task SetDefaultMethodAsync(string customerRef, string methodRef, CancellationToken ct)
    {
        RequireCustomer(customerRef, nameof(customerRef));
        RequireMethod(methodRef, nameof(methodRef));
        var method = await StripeAttachedMethod.FindAsync(_api, customerRef, methodRef, ct);
        if (method is null || !method.IsCard)
        {
            throw new ArgumentException(
                "The payment method is not a card attached to the customer.", nameof(methodRef));
        }

        var updated = await _api.SetDefaultMethodAsync(customerRef, methodRef, ct);
        if (!string.Equals(updated.Id, customerRef, StringComparison.Ordinal)
            || !string.Equals(updated.DefaultMethodId, methodRef, StringComparison.Ordinal))
        {
            throw StripeApiException.InvalidResponse();
        }
    }

    /// <summary>Detaches a saved card from the customer.</summary>
    /// <param name="customerRef">The Stripe customer id.</param>
    /// <param name="methodRef">The payment method id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// A task that completes when the method is no longer attached to the customer. A method that is already gone, or
    /// that belongs to another customer, is left alone: only the customer's own method is ever detached.
    /// </returns>
    /// <exception cref="ArgumentException">An id has the wrong shape.</exception>
    /// <exception cref="StripeApiException">Stripe failed, or did not confirm the detach.</exception>
    public async Task RemoveMethodAsync(string customerRef, string methodRef, CancellationToken ct)
    {
        RequireCustomer(customerRef, nameof(customerRef));
        RequireMethod(methodRef, nameof(methodRef));
        var method = await StripeAttachedMethod.FindAsync(_api, customerRef, methodRef, ct);
        if (method is null)
        {
            return;
        }

        var detached = await _api.DetachPaymentMethodAsync(methodRef, ct);
        if (detached.CustomerId is not null)
        {
            throw StripeApiException.InvalidResponse();
        }

        _logger.LogInformation(
            "Detached Stripe payment method {MethodId} from customer {CustomerId}", methodRef, customerRef);
    }

    /// <summary>Maps a card to the member the host shows.</summary>
    /// <param name="method">The card.</param>
    /// <param name="defaultMethodId">The customer's default method, or null.</param>
    /// <returns>The saved method, with only the display members Stripe's words map to.</returns>
    /// <exception cref="StripeApiException">The id is not a payment method id.</exception>
    private static SavedMethod ToSavedMethod(StripePaymentMethod method, string? defaultMethodId)
    {
        if (!StripeIds.IsPaymentMethod(method.Id))
        {
            throw StripeApiException.InvalidResponse();
        }

        return new SavedMethod(
            method.Id,
            StripeCardDisplay.Brand(method.Brand),
            StripeCardDisplay.Last4(method.Last4),
            method.ExpiryMonth,
            method.ExpiryYear,
            string.Equals(defaultMethodId, method.Id, StringComparison.Ordinal));
    }

    /// <summary>Refuses a value that is not a Stripe customer id.</summary>
    /// <param name="value">The value.</param>
    /// <param name="parameter">The parameter that held it.</param>
    /// <exception cref="ArgumentException">The value is not a customer id.</exception>
    private static void RequireCustomer(string? value, string parameter)
    {
        if (!StripeIds.IsCustomer(value))
        {
            throw new ArgumentException("The customer reference is not a Stripe customer id.", parameter);
        }
    }

    /// <summary>Refuses a value that is not a Stripe payment method id.</summary>
    /// <param name="value">The value.</param>
    /// <param name="parameter">The parameter that held it.</param>
    /// <exception cref="ArgumentException">The value is not a payment method id.</exception>
    private static void RequireMethod(string? value, string parameter)
    {
        if (!StripeIds.IsPaymentMethod(value))
        {
            throw new ArgumentException("The method reference is not a Stripe payment method id.", parameter);
        }
    }
}
