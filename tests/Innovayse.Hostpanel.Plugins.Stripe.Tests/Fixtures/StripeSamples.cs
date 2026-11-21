using System.Text.Json;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>
/// Builds the JSON bodies Stripe answers the stored credential calls with. The ids are invented and cannot work
/// anywhere; each builder writes only the members the plugin reads, in the shape the Stripe documentation shows.
/// </summary>
public static class StripeSamples
{
    /// <summary>A customer id.</summary>
    public const string CustomerId = "cus_Test1";

    /// <summary>The id of another customer.</summary>
    public const string OtherCustomerId = "cus_Other2";

    /// <summary>A payment method id.</summary>
    public const string MethodId = "pm_Test1";

    /// <summary>A PaymentIntent id.</summary>
    public const string IntentId = "pi_Test1";

    /// <summary>A Checkout Session id in setup mode.</summary>
    public const string SessionId = "cs_test_setup1";

    /// <summary>The host's idempotency key of a charge.</summary>
    public const string ChargeKey = "attempt-0001";

    /// <summary>The client reference the host uses.</summary>
    public const string ClientReference = "client-7";

    /// <summary>The page Stripe names for authentication.</summary>
    public const string AuthenticationUrl = "https://hooks.stripe.com/redirect/authenticate/src_test_1";

    /// <summary>The sentence Stripe puts in a refusal; a test asserts it never reaches a log or an exception.</summary>
    public const string VendorMessage = "VENDOR-MESSAGE-MARKER";

    /// <summary>Parses JSON text into an element that outlives its document.</summary>
    /// <param name="json">The JSON text.</param>
    /// <returns>The root element.</returns>
    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>Builds a customer.</summary>
    /// <param name="id">The customer id.</param>
    /// <param name="reference">The client reference in the metadata, or null for none.</param>
    /// <param name="defaultMethod">The default payment method, or null for none.</param>
    /// <param name="created">The creation time in Unix seconds.</param>
    /// <returns>The JSON text.</returns>
    public static string Customer(
        string id = CustomerId,
        string? reference = ClientReference,
        string? defaultMethod = null,
        long created = 1700000000)
    {
        var metadata = new Dictionary<string, object?>();
        if (reference is not null)
        {
            metadata["clientReference"] = reference;
        }

        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = id,
            ["object"] = "customer",
            ["created"] = created,
            ["metadata"] = metadata,
            ["invoice_settings"] = new Dictionary<string, object?> { ["default_payment_method"] = defaultMethod },
        });
    }

    /// <summary>Builds a payment method.</summary>
    /// <param name="id">The payment method id.</param>
    /// <param name="customer">The customer it is attached to, or null for none.</param>
    /// <param name="type">Stripe's method type; <c>sepa_debit</c> carries its last four digits and no expiry.</param>
    /// <param name="brand">The card brand word.</param>
    /// <param name="last4">The last four digits.</param>
    /// <param name="month">The expiry month.</param>
    /// <param name="year">The expiry year.</param>
    /// <returns>The JSON text.</returns>
    public static string Method(
        string id = MethodId,
        string? customer = CustomerId,
        string type = "card",
        string brand = "visa",
        string last4 = "4242",
        long month = 12,
        long year = 2030)
    {
        var card = new Dictionary<string, object?>
        {
            ["brand"] = brand,
            ["last4"] = last4,
            ["exp_month"] = month,
            ["exp_year"] = year,
        };
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = id,
            ["object"] = "payment_method",
            ["type"] = type,
            ["customer"] = customer,
            ["card"] = type == "card" ? card : null,
            ["sepa_debit"] = type == "sepa_debit"
                ? new Dictionary<string, object?> { ["last4"] = last4, ["country"] = "DE" }
                : null,
        });
    }

    /// <summary>Builds a PaymentIntent.</summary>
    /// <param name="status">Stripe's status word.</param>
    /// <param name="received">The amount received in Stripe's units, or null.</param>
    /// <param name="currency">The lower-case currency, or null.</param>
    /// <param name="customer">The customer, or null.</param>
    /// <param name="key">The host key in the metadata, or null for none.</param>
    /// <param name="errorCode">The code of the last payment error, or null for none.</param>
    /// <param name="declineCode">The decline code of the last payment error, or null for none.</param>
    /// <param name="redirectUrl">The authentication page of the next action, or null for none.</param>
    /// <param name="id">The intent id.</param>
    /// <returns>The JSON text.</returns>
    public static string Intent(
        string status,
        long? received = null,
        string? currency = "usd",
        string? customer = CustomerId,
        string? key = ChargeKey,
        string? errorCode = null,
        string? declineCode = null,
        string? redirectUrl = null,
        string id = IntentId)
    {
        var metadata = new Dictionary<string, object?>();
        if (key is not null)
        {
            metadata["hostChargeKey"] = key;
        }

        var intent = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["object"] = "payment_intent",
            ["status"] = status,
            ["amount_received"] = received,
            ["currency"] = currency,
            ["customer"] = customer,
            ["metadata"] = metadata,
        };
        if (errorCode is not null)
        {
            intent["last_payment_error"] = new Dictionary<string, object?>
            {
                ["type"] = "card_error",
                ["code"] = errorCode,
                ["decline_code"] = declineCode,
            };
        }

        if (redirectUrl is not null)
        {
            intent["next_action"] = new Dictionary<string, object?>
            {
                ["type"] = "redirect_to_url",
                ["redirect_to_url"] = new Dictionary<string, object?>
                {
                    ["url"] = redirectUrl,
                    ["return_url"] = "https://portal.example.com/back",
                },
            };
        }

        return JsonSerializer.Serialize(intent);
    }

    /// <summary>Builds the 402 body Stripe answers a refused card with: the error carries the intent.</summary>
    /// <param name="code">The error code.</param>
    /// <param name="customer">The customer of the intent.</param>
    /// <param name="key">The host key in the intent's metadata.</param>
    /// <param name="declineCode">The decline code of the issuer's reason, or null for none.</param>
    /// <returns>The JSON text.</returns>
    public static string CardError(
        string code = "card_declined",
        string? customer = CustomerId,
        string? key = ChargeKey,
        string? declineCode = null)
    {
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["error"] = new Dictionary<string, object?>
            {
                ["type"] = "card_error",
                ["code"] = code,
                ["decline_code"] = declineCode,
                ["message"] = VendorMessage,
                ["payment_intent"] = Parse(
                    Intent(
                        "requires_payment_method",
                        customer: customer,
                        key: key,
                        errorCode: code,
                        declineCode: declineCode)),
            },
        });
    }

    /// <summary>Builds a Checkout Session in setup mode.</summary>
    /// <param name="status">The session status word.</param>
    /// <param name="setupStatus">The status word of the SetupIntent behind it, or null for none.</param>
    /// <param name="method">The payment method the SetupIntent stored (JSON text), or null for none.</param>
    /// <param name="customer">The customer, or null.</param>
    /// <param name="id">The session id.</param>
    /// <param name="url">The hosted page, or null.</param>
    /// <returns>The JSON text.</returns>
    public static string SetupSession(
        string status = "complete",
        string? setupStatus = "succeeded",
        string? method = null,
        string? customer = CustomerId,
        string id = SessionId,
        string? url = null)
    {
        var session = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["object"] = "checkout.session",
            ["mode"] = "setup",
            ["status"] = status,
            ["customer"] = customer,
            ["url"] = url,
        };
        if (setupStatus is not null)
        {
            session["setup_intent"] = new Dictionary<string, object?>
            {
                ["id"] = "seti_Test1",
                ["status"] = setupStatus,
                ["payment_method"] = method is null ? null : Parse(method),
            };
        }

        return JsonSerializer.Serialize(session);
    }

    /// <summary>Builds a list answer.</summary>
    /// <param name="hasMore">Whether Stripe holds more items than the page.</param>
    /// <param name="items">The items, each as JSON text.</param>
    /// <returns>The JSON text.</returns>
    public static string List(bool hasMore, params string[] items)
    {
        return Collection("list", hasMore, items);
    }

    /// <summary>Builds a search answer, which Stripe shapes like a list but names a search result.</summary>
    /// <param name="hasMore">Whether Stripe holds more matches than the answer returned.</param>
    /// <param name="items">The matches, each as JSON text.</param>
    /// <returns>The JSON text.</returns>
    public static string SearchResult(bool hasMore, params string[] items)
    {
        return Collection("search_result", hasMore, items);
    }

    /// <summary>Builds the answer of a list or a search: an object name, the items and the flag for more.</summary>
    /// <param name="kind">Stripe's name of the object: <c>list</c> or <c>search_result</c>.</param>
    /// <param name="hasMore">Whether Stripe holds more items than the answer returned.</param>
    /// <param name="items">The items, each as JSON text.</param>
    /// <returns>The JSON text.</returns>
    private static string Collection(string kind, bool hasMore, string[] items)
    {
        return "{\"object\":\"" + kind + "\",\"data\":[" + string.Join(",", items) + "],\"has_more\":" + (
            hasMore ? "true" : "false") + "}";
    }
}
