using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// The use cases that charge a saved card or SEPA bank account without the payer present and find that charge again.
/// A charge is a PaymentIntent confirmed off session (a bank debit stays processing for days, which is a pending
/// outcome the host resolves by looking the charge up again); a card that needs the payer to authenticate is sent
/// through Stripe's own authentication page; a refusal is an outcome, never an exception. The host's idempotency key
/// reaches Stripe as the <c>Idempotency-Key</c> and is kept in the intent's metadata, which is how
/// <see cref="FindChargeAsync"/> finds the charge when the first answer was lost.
/// </summary>
internal sealed class StripeStoredChargeService
{
    /// <summary>The longest invoice reference sent to Stripe; its metadata values and description are longer.</summary>
    private const int MaxInvoiceReferenceLength = 200;

    /// <summary>The Stripe calls.</summary>
    private readonly IStripeStoredApi _api;

    /// <summary>The alpha code of the currency this plugin instance charges in, upper case.</summary>
    private readonly string _currency;

    /// <summary>Whether a charge may be made in any currency the plugin offers instead of only in <see cref="_currency"/>.</summary>
    private readonly bool _multiCurrency;

    /// <summary>
    /// Structured logger; it never receives a secret, a card detail or text taken from Stripe's answer.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StripeStoredChargeService"/> class.</summary>
    /// <param name="api">The Stripe calls.</param>
    /// <param name="currency">The alpha code of the currency this plugin instance charges in, upper case.</param>
    /// <param name="multiCurrency">Whether a charge may be made in any currency the plugin offers.</param>
    /// <param name="logger">Structured logger.</param>
    public StripeStoredChargeService(IStripeStoredApi api, string currency, bool multiCurrency, ILogger logger)
    {
        _api = api;
        _currency = currency;
        _multiCurrency = multiCurrency;
        _logger = logger;
    }

    /// <summary>Charges a saved card.</summary>
    /// <param name="instruction">The customer, card, amount, currency, invoice reference and idempotency key.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// How the charge ended. A card the issuer declined, one that is not attached to the customer and one that needs
    /// the payer to authenticate without a return address are declined; one that needs authentication is action
    /// required with Stripe's page.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="instruction"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// An id, the key, the invoice reference, the return address or the currency is unusable.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The amount is not above zero, or cannot be written in Stripe's units.
    /// </exception>
    /// <exception cref="StripeApiException">
    /// Stripe failed for a reason other than the card, the lookup of the key could not be made complete, or the attempt
    /// failed with a code the plugin does not know, so it is unknown whether money moved.
    /// </exception>
    public async Task<StoredChargeResult> ChargeAsync(StoredChargeInstruction instruction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        var currency = Validate(instruction);
        var amount = StripeAmount.ToStripe(instruction.AmountMinor, currency);

        // The key is looked up before anything is posted. Stripe forgets an Idempotency-Key after 24 hours, so a repeat
        // of an attempt that came later would create a second intent and charge twice; the key kept in the intent's
        // metadata does not expire. It also answers a repeat after the card was removed, which must not turn a taken
        // payment into a decline.
        var earlier = await FindIntentAsync(instruction.CustomerRef, instruction.IdempotencyKey, ct);
        if (earlier is not null)
        {
            return await ResolveAsync(earlier, instruction, ct);
        }

        var method = await StripeAttachedMethod.FindAsync(_api, instruction.CustomerRef, instruction.MethodRef, ct);
        if (method is null || !StripeMethodTypes.CanCharge(method.Type, currency))
        {
            _logger.LogWarning(
                "Stripe payment method {MethodId} is not a card or bank account of the customer that can be charged in "
                + "{Currency}; nothing was charged",
                instruction.MethodRef,
                currency);
            return StripeChargeMapper.Declined;
        }

        var intent = await _api.CreatePaymentIntentAsync(
            new StripeIntentInstruction(
                instruction.CustomerRef,
                instruction.MethodRef,
                method.Type,
                amount,
                currency,
                StripeText.Truncate(instruction.InvoiceReference.Trim(), MaxInvoiceReferenceLength),
                instruction.IdempotencyKey,
                StripeIdempotency.StoredChargeKey(instruction.IdempotencyKey)),
            ct);
        return await ResolveAsync(intent, instruction, ct);
    }

    /// <summary>Answers whether a key ever charged, and how that charge stands now.</summary>
    /// <param name="customerRef">The Stripe customer id the charge was made for.</param>
    /// <param name="idempotencyKey">The host's key the charge was made with.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// The lookup. Not found is returned only when the customer's newest intents were read and, if the customer has
    /// older ones, Stripe's search for the key found nothing; a charge still waiting for the payer answers action
    /// required with the page, or without one while the page is not yet opened.
    /// </returns>
    /// <exception cref="ArgumentException">An id or the key is unusable.</exception>
    /// <exception cref="StripeApiException">
    /// Stripe failed, the lookup could not be made complete, or the charge failed with a code the plugin does not know,
    /// so the lookup cannot be answered.
    /// </exception>
    public async Task<StoredChargeLookup> FindChargeAsync(
        string customerRef, string idempotencyKey, CancellationToken ct)
    {
        if (!StripeIds.IsCustomer(customerRef))
        {
            throw new ArgumentException("The customer reference is not a Stripe customer id.", nameof(customerRef));
        }

        if (!StripeIds.IsChargeKey(idempotencyKey))
        {
            throw new ArgumentException("The idempotency key is not usable.", nameof(idempotencyKey));
        }

        var intent = await FindIntentAsync(customerRef, idempotencyKey, ct);
        if (intent is null)
        {
            return new StoredChargeLookup(false, null, null, null, null, null);
        }

        RequireOwn(intent, customerRef, idempotencyKey);
        var result = StripeChargeMapper.Map(intent, _logger);
        return new StoredChargeLookup(
            true, result.Outcome, result.TransactionId, result.AmountMinor, result.Currency, result.ActionUrl);
    }

    /// <summary>Checks an instruction before anything is sent.</summary>
    /// <param name="instruction">The instruction.</param>
    /// <returns>The alpha code of the currency to charge in, which is the one this plugin instance is set to, or any the plugin offers when it charges in several.</returns>
    /// <exception cref="ArgumentException">
    /// An id, the key, the invoice reference, the return address or the currency is unusable.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">The amount is not above zero.</exception>
    private string Validate(StoredChargeInstruction instruction)
    {
        if (!StripeIds.IsCustomer(instruction.CustomerRef))
        {
            throw new ArgumentException("The customer reference is not a Stripe customer id.", nameof(instruction));
        }

        if (!StripeIds.IsPaymentMethod(instruction.MethodRef))
        {
            throw new ArgumentException("The method reference is not a Stripe payment method id.", nameof(instruction));
        }

        if (!StripeIds.IsChargeKey(instruction.IdempotencyKey))
        {
            throw new ArgumentException("The idempotency key is not usable.", nameof(instruction));
        }

        if (instruction.AmountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(instruction), "A charge needs an amount above zero.");
        }

        if (string.IsNullOrWhiteSpace(instruction.InvoiceReference))
        {
            throw new ArgumentException("A charge needs an invoice reference.", nameof(instruction));
        }

        // https only: the payer is sent back to this address carrying the order, so it must not travel in clear.
        if (instruction.ReturnUrl is not null && !StripeUrls.IsHttps(instruction.ReturnUrl))
        {
            throw new ArgumentException("The return URL must be an absolute https address.", nameof(instruction));
        }

        var alpha = StripeCurrency.FindAlpha(instruction.Currency);
        if (alpha is null || (!_multiCurrency && !string.Equals(alpha, _currency, StringComparison.Ordinal)))
        {
            throw new ArgumentException(
                "The currency is not the one this Stripe instance charges in.", nameof(instruction));
        }

        return alpha;
    }

    /// <summary>
    /// Turns an intent into the outcome of the charge. An off session attempt that stopped for authentication leaves
    /// the intent without a page, so it is confirmed again with the payer present, which makes Stripe name the page.
    /// </summary>
    /// <param name="intent">The intent the charge made or found.</param>
    /// <param name="instruction">The instruction the charge was made with.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="StripeApiException">Stripe failed, or answered about another charge.</exception>
    private async Task<StoredChargeResult> ResolveAsync(
        StripePaymentIntent intent, StoredChargeInstruction instruction, CancellationToken ct)
    {
        RequireOwn(intent, instruction.CustomerRef, instruction.IdempotencyKey);
        var result = StripeChargeMapper.Map(intent, _logger);
        if (result.Outcome != StoredChargeOutcome.ActionRequired || result.ActionUrl is not null)
        {
            return result;
        }

        if (instruction.ReturnUrl is null)
        {
            _logger.LogWarning(
                "Stripe payment intent {IntentId} needs the payer to authenticate and no return address was given",
                intent.Id);
            return StripeChargeMapper.Declined;
        }

        var confirmed = await _api.ConfirmPaymentIntentAsync(
            new StripeConfirmInstruction(
                intent.Id,
                instruction.MethodRef,
                instruction.ReturnUrl,
                StripeIdempotency.AuthenticationKey(instruction.IdempotencyKey)),
            ct);
        RequireOwn(confirmed, instruction.CustomerRef, instruction.IdempotencyKey);
        var next = StripeChargeMapper.Map(confirmed, _logger);
        if (next.Outcome == StoredChargeOutcome.ActionRequired && next.ActionUrl is null)
        {
            _logger.LogWarning("Stripe payment intent {IntentId} still names no authentication page", intent.Id);
            return StripeChargeMapper.Pending;
        }

        return next;
    }

    /// <summary>
    /// Finds the intent a key charged. Stripe cannot look an idempotency key up, so the key is kept in the intent's
    /// metadata. The customer's newest intents are read from a list, which Stripe answers at once, so a charge made a
    /// moment ago is found. Only when the customer has older intents too is one search by customer and key made, so the
    /// lookup is two calls however long the history is. Stripe documents a search as behind writes by under a minute,
    /// and by up to an hour in an outage; the plugin assumes the customer is not charged a hundred times (what a page
    /// of the list holds) in that time, so an intent the search cannot show yet is among the ones the list returned.
    /// </summary>
    /// <param name="customerRef">The Stripe customer id.</param>
    /// <param name="idempotencyKey">The host's key.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The intent, or null when neither the list nor the search holds one for the key.</returns>
    /// <exception cref="StripeApiException">
    /// Stripe failed, or the lookup could not be made complete (<see cref="StripeFailureKind.LookupIncomplete"/>): the
    /// key cannot be put into a search, or the search holds more matches than it returned. The absence of the key
    /// cannot be trusted then.
    /// </exception>
    private async Task<StripePaymentIntent?> FindIntentAsync(
        string customerRef, string idempotencyKey, CancellationToken ct)
    {
        var newest = await _api.ListPaymentIntentsAsync(customerRef, ct);
        var match = PickByKey(newest, idempotencyKey);
        if (match is not null || !newest.HasMore)
        {
            return match;
        }

        if (!StripeIds.IsSearchableChargeKey(idempotencyKey))
        {
            throw StripeApiException.LookupIncomplete();
        }

        var found = await _api.SearchPaymentIntentsAsync(customerRef, idempotencyKey, ct);
        match = PickByKey(found, idempotencyKey);
        if (match is null && found.HasMore)
        {
            throw StripeApiException.LookupIncomplete();
        }

        return match;
    }

    /// <summary>
    /// Picks the intent that carries a key out of a page. A search ignores case, so the key is compared exactly.
    /// </summary>
    /// <param name="page">The page of intents.</param>
    /// <param name="idempotencyKey">The host's key.</param>
    /// <returns>The intent, or null when none carries the key.</returns>
    private static StripePaymentIntent? PickByKey(StripePaymentIntentPage page, string idempotencyKey)
    {
        return page.Items.FirstOrDefault(
            intent => string.Equals(intent.ChargeKey, idempotencyKey, StringComparison.Ordinal));
    }

    /// <summary>Refuses an intent that is not the charge asked about: another id shape, customer or key.</summary>
    /// <param name="intent">The intent.</param>
    /// <param name="customerRef">The customer the charge was made for.</param>
    /// <param name="idempotencyKey">The host's key of the charge.</param>
    /// <exception cref="StripeApiException">The intent is not the charge asked about.</exception>
    private static void RequireOwn(StripePaymentIntent intent, string customerRef, string idempotencyKey)
    {
        if (!StripeIds.IsPaymentIntent(intent.Id)
            || !string.Equals(intent.CustomerId, customerRef, StringComparison.Ordinal)
            || !string.Equals(intent.ChargeKey, idempotencyKey, StringComparison.Ordinal))
        {
            throw StripeApiException.InvalidResponse();
        }
    }
}
