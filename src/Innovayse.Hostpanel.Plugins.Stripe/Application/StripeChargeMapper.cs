using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// Turns a PaymentIntent into the outcome the host acts on. A charge is reported as taken only when Stripe states the
/// amount and the currency it took in a form the host can check; anything less is pending with a warning, which takes
/// nothing on the host's side and keeps the invoice open for an operator.
/// </summary>
internal static class StripeChargeMapper
{
    /// <summary>The reason logged when Stripe states no currency this plugin offers.</summary>
    private const string CurrencyUnknown = "the received currency is missing or unknown";

    /// <summary>The reason logged when Stripe states no positive amount.</summary>
    private const string AmountNotPositive = "the received amount is missing or not positive";

    /// <summary>The reason logged when the intent waits for the payer but names no page to send the payer to.</summary>
    private const string NoActionPage = "the intent waits for the payer and names no https page";

    /// <summary>The reason logged when the intent awaits a method and states why its last attempt failed.</summary>
    private const string NoReason = "the intent awaits a method and states no reason";

    /// <summary>The reason logged when the intent is in a state this plugin does not settle on.</summary>
    private const string StateUnknown = "the intent is in a state this plugin does not know";

    /// <summary>Gets the result of a charge that took no money and never will.</summary>
    public static readonly StoredChargeResult Declined = new(StoredChargeOutcome.Declined, null, null, null, null);

    /// <summary>Gets the result of a charge that is not settled, which the host never treats as paid.</summary>
    public static readonly StoredChargeResult Pending = new(StoredChargeOutcome.Pending, null, null, null, null);

    /// <summary>Maps a PaymentIntent to the outcome of the charge it stands for.</summary>
    /// <param name="intent">The intent, already checked to be the one the host asked about.</param>
    /// <param name="logger">Receives the warning when an intent is held as pending.</param>
    /// <returns>
    /// The result. An intent that waits for the payer to authenticate without naming a page is
    /// <see cref="StoredChargeOutcome.ActionRequired"/> with no address, which the caller completes.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The intent has a status this mapping does not cover.</exception>
    public static StoredChargeResult Map(StripePaymentIntent intent, ILogger logger)
    {
        return intent.Status switch
        {
            StripeIntentStatus.Succeeded => Succeeded(intent, logger),
            StripeIntentStatus.Processing => Pending,
            StripeIntentStatus.RequiresConfirmation => Pending,
            StripeIntentStatus.RequiresCapture => Pending,
            StripeIntentStatus.RequiresAction => AwaitingPayer(intent, logger),
            StripeIntentStatus.RequiresPaymentMethod => AfterAttempt(intent, logger),
            StripeIntentStatus.Canceled => Declined,
            StripeIntentStatus.Unknown => Hold(intent, logger, StateUnknown),
            _ => throw new ArgumentOutOfRangeException(nameof(intent), intent.Status, "Unhandled intent status."),
        };
    }

    /// <summary>Maps an intent that took the money.</summary>
    /// <param name="intent">The intent.</param>
    /// <param name="logger">Receives the warning when the intent is held.</param>
    /// <returns>Succeeded with the amount and currency Stripe states, or pending when either is missing.</returns>
    private static StoredChargeResult Succeeded(StripePaymentIntent intent, ILogger logger)
    {
        if (intent.Currency is not { } code || !StripeCurrency.TryGetNumeric(code, out var numeric))
        {
            return Hold(intent, logger, CurrencyUnknown);
        }

        var amountMinor = intent.AmountReceived is { } received ? StripeAmount.ToMinorUnits(received, code) : null;
        if (amountMinor is not > 0)
        {
            return Hold(intent, logger, AmountNotPositive);
        }

        return new StoredChargeResult(StoredChargeOutcome.Succeeded, intent.Id, amountMinor, numeric, null);
    }

    /// <summary>Maps an intent that waits for the payer to authenticate.</summary>
    /// <param name="intent">The intent.</param>
    /// <param name="logger">Receives the warning when the intent is held.</param>
    /// <returns>Action required with the page, or pending when Stripe names no https page.</returns>
    private static StoredChargeResult AwaitingPayer(StripePaymentIntent intent, ILogger logger)
    {
        if (!StripeUrls.IsHttps(intent.ActionUrl))
        {
            return Hold(intent, logger, NoActionPage);
        }

        return new StoredChargeResult(StoredChargeOutcome.ActionRequired, null, null, null, intent.ActionUrl);
    }

    /// <summary>Maps an intent that is back to awaiting a method, which is where a failed attempt leaves it.</summary>
    /// <param name="intent">The intent.</param>
    /// <param name="logger">Receives the line about a refusal, or the warning when the intent is held.</param>
    /// <returns>
    /// Action required without a page when the issuer wants the payer to authenticate; declined for any refusal;
    /// pending when Stripe states no reason.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The intent has a reason this mapping does not cover.</exception>
    private static StoredChargeResult AfterAttempt(StripePaymentIntent intent, ILogger logger)
    {
        switch (intent.Error)
        {
            case StripePaymentError.None:
                return Hold(intent, logger, NoReason);
            case StripePaymentError.AuthenticationRequired:
                return new StoredChargeResult(StoredChargeOutcome.ActionRequired, null, null, null, null);
            case StripePaymentError.CardDeclined:
            case StripePaymentError.OtherRefusal:
                logger.LogInformation(
                    "Stripe refused payment intent {IntentId}: {Reason}", intent.Id, intent.ErrorCode ?? "unspecified");
                return Declined;
            default:
                throw new ArgumentOutOfRangeException(nameof(intent), intent.Error, "Unhandled payment error.");
        }
    }

    /// <summary>Answers pending for an intent that cannot be reported as settled, and logs why.</summary>
    /// <param name="intent">The intent.</param>
    /// <param name="logger">Receives the warning.</param>
    /// <param name="reason">The fixed reason, never text taken from Stripe's answer.</param>
    /// <returns>The pending result.</returns>
    private static StoredChargeResult Hold(StripePaymentIntent intent, ILogger logger, string reason)
    {
        logger.LogWarning("Stripe payment intent {IntentId} is held as pending: {Reason}", intent.Id, reason);
        return Pending;
    }
}
