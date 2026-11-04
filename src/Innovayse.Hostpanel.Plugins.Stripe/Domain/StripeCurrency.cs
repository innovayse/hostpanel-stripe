namespace Innovayse.Hostpanel.Plugins.Stripe.Domain;

/// <summary>
/// The currencies the plugin offers. The host speaks ISO 4217 numeric codes and Stripe speaks lower-case alpha
/// codes, so this table is the one place the two meet; the <c>currency</c> setting of <c>plugin.json</c> lists
/// exactly these alpha codes, and a test keeps the two in step.
/// </summary>
internal static class StripeCurrency
{
    /// <summary>The alpha code used when the administrator has not chosen one.</summary>
    public const string DefaultAlpha = "USD";

    /// <summary>The numeric code reported while the configured currency is not one this plugin knows; it matches no invoice.</summary>
    public const string UnknownNumeric = "000";

    /// <summary>Alpha code to ISO 4217 numeric code, in the order the setting lists them.</summary>
    private static readonly Dictionary<string, string> NumericByAlpha = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = "840", ["EUR"] = "978", ["GBP"] = "826", ["CAD"] = "124", ["AUD"] = "036",
        ["NZD"] = "554", ["CHF"] = "756", ["SEK"] = "752", ["NOK"] = "578", ["DKK"] = "208",
        ["PLN"] = "985", ["CZK"] = "203", ["HUF"] = "348", ["RON"] = "946", ["BGN"] = "975",
        ["ISK"] = "352", ["JPY"] = "392", ["KRW"] = "410", ["CNY"] = "156", ["HKD"] = "344",
        ["SGD"] = "702", ["THB"] = "764", ["MYR"] = "458", ["PHP"] = "608", ["IDR"] = "360",
        ["INR"] = "356", ["VND"] = "704", ["AED"] = "784", ["SAR"] = "682", ["ILS"] = "376",
        ["TRY"] = "949", ["BRL"] = "986", ["MXN"] = "484", ["CLP"] = "152", ["ZAR"] = "710",
        ["AMD"] = "051", ["GEL"] = "981", ["UAH"] = "980", ["KZT"] = "398", ["UGX"] = "800",
        ["BHD"] = "048", ["JOD"] = "400", ["KWD"] = "414", ["OMR"] = "512", ["TND"] = "788",
    };

    /// <summary>Gets every alpha code the plugin offers, upper case, in the order the setting lists them.</summary>
    public static IReadOnlyList<string> AllAlpha { get; } = NumericByAlpha.Keys.ToList();

    /// <summary>Looks up the ISO 4217 numeric code of an alpha code.</summary>
    /// <param name="alpha">The alpha code, any case.</param>
    /// <param name="numeric">The three digit numeric code when the result is <see langword="true"/>; otherwise empty.</param>
    /// <returns><see langword="true"/> when the plugin offers the currency.</returns>
    public static bool TryGetNumeric(string? alpha, out string numeric)
    {
        if (alpha is not null && NumericByAlpha.TryGetValue(alpha.Trim(), out var found))
        {
            numeric = found;
            return true;
        }

        numeric = string.Empty;
        return false;
    }

    /// <summary>Looks up the alpha code of an ISO 4217 numeric code.</summary>
    /// <param name="numeric">The three digit numeric code.</param>
    /// <returns>The upper-case alpha code, or <see langword="null"/> when the plugin does not offer the currency.</returns>
    public static string? FindAlpha(string? numeric)
    {
        foreach (var (alpha, code) in NumericByAlpha)
        {
            if (string.Equals(code, numeric, StringComparison.Ordinal))
            {
                return alpha;
            }
        }

        return null;
    }
}
