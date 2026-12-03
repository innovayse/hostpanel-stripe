namespace Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Json;

/// <summary>The names of the members read from Stripe's JSON, written once.</summary>
internal static class StripeFields
{
    /// <summary>The object id.</summary>
    public const string Id = "id";

    /// <summary>The hosted page address of a session.</summary>
    public const string Url = "url";

    /// <summary>The lifecycle state of a session.</summary>
    public const string Status = "status";

    /// <summary>Whether the session has been paid.</summary>
    public const string PaymentStatus = "payment_status";

    /// <summary>The payment intent id.</summary>
    public const string PaymentIntent = "payment_intent";

    /// <summary>The session total in Stripe's units.</summary>
    public const string AmountTotal = "amount_total";

    /// <summary>The amount refunded so far on a charge, in Stripe's units.</summary>
    public const string AmountRefunded = "amount_refunded";

    /// <summary>The lower-case currency code.</summary>
    public const string Currency = "currency";

    /// <summary>The merchant reference sent when the session was opened.</summary>
    public const string ClientReferenceId = "client_reference_id";

    /// <summary>The event type.</summary>
    public const string Type = "type";

    /// <summary>The event payload wrapper.</summary>
    public const string Data = "data";

    /// <summary>The object an event is about.</summary>
    public const string Object = "object";

    /// <summary>The error wrapper of a failed call.</summary>
    public const string Error = "error";

    /// <summary>The machine readable code inside an error.</summary>
    public const string Code = "code";

    /// <summary>The issuer's reason inside a card error.</summary>
    public const string DeclineCode = "decline_code";

    /// <summary>The customer an object belongs to.</summary>
    public const string Customer = "customer";

    /// <summary>The free form members a request stored on an object.</summary>
    public const string Metadata = "metadata";

    /// <summary>The creation time of an object, in Unix seconds.</summary>
    public const string Created = "created";

    /// <summary>The invoice settings of a customer.</summary>
    public const string InvoiceSettings = "invoice_settings";

    /// <summary>The default payment method inside the invoice settings of a customer.</summary>
    public const string DefaultPaymentMethod = "default_payment_method";

    /// <summary>The card members of a payment method.</summary>
    public const string Card = "card";

    /// <summary>The SEPA Direct Debit members of a payment method.</summary>
    public const string SepaDebit = "sepa_debit";

    /// <summary>The card network of a card.</summary>
    public const string Brand = "brand";

    /// <summary>The last four digits of a card.</summary>
    public const string Last4 = "last4";

    /// <summary>The expiry month of a card.</summary>
    public const string ExpMonth = "exp_month";

    /// <summary>The expiry year of a card.</summary>
    public const string ExpYear = "exp_year";

    /// <summary>The amount a PaymentIntent took, in Stripe's units.</summary>
    public const string AmountReceived = "amount_received";

    /// <summary>The error that stopped the last attempt on a PaymentIntent.</summary>
    public const string LastPaymentError = "last_payment_error";

    /// <summary>What the payer must still do before a PaymentIntent can finish.</summary>
    public const string NextAction = "next_action";

    /// <summary>The page the payer is sent to, inside the next action.</summary>
    public const string RedirectToUrl = "redirect_to_url";

    /// <summary>The SetupIntent behind a Checkout Session in setup mode.</summary>
    public const string SetupIntent = "setup_intent";

    /// <summary>The payment method a SetupIntent stored.</summary>
    public const string PaymentMethod = "payment_method";

    /// <summary>Whether a list answer has more items than the page holds.</summary>
    public const string HasMore = "has_more";

    /// <summary>The metadata member that holds the host's client reference.</summary>
    public const string ClientReferenceMeta = "clientReference";

    /// <summary>The metadata member that holds the host's idempotency key of a charge.</summary>
    public const string ChargeKeyMeta = "hostChargeKey";

    /// <summary>The metadata member that holds the host's invoice reference.</summary>
    public const string InvoiceReferenceMeta = "invoiceReference";

    /// <summary>The account member that tells whether it may take payments.</summary>
    public const string ChargesEnabled = "charges_enabled";

    /// <summary>The amount of a dispute, a refund or a PaymentIntent, in Stripe's units.</summary>
    public const string Amount = "amount";

    /// <summary>The latest charge of a PaymentIntent.</summary>
    public const string LatestCharge = "latest_charge";

    /// <summary>The dispute of a charge.</summary>
    public const string Dispute = "dispute";
}
