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
}
