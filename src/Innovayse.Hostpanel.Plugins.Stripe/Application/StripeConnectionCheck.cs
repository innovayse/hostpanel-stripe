using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Lifecycle;
using Innovayse.Hostpanel.Plugins.Stripe.Application.Interfaces;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Stripe.Application;

/// <summary>
/// The check behind the admin's Test connection: it reads the account the secret key belongs to, which proves the key
/// works and tells whether the account takes payments. Every detail is a fixed sentence, never text from Stripe.
/// </summary>
internal sealed class StripeConnectionCheck
{
    /// <summary>Stripe's status for a key it does not accept.</summary>
    private const int UnauthorizedStatus = 401;

    /// <summary>Stripe's status for a key that lacks the permission of a call.</summary>
    private const int ForbiddenStatus = 403;

    /// <summary>The Stripe calls the check makes.</summary>
    private readonly IStripeApi _api;

    /// <summary>Whether a webhook signing secret is saved.</summary>
    private readonly bool _webhookConfigured;

    /// <summary>Structured logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StripeConnectionCheck"/> class.</summary>
    /// <param name="api">The Stripe calls the check makes.</param>
    /// <param name="webhookConfigured">Whether a webhook signing secret is saved.</param>
    /// <param name="logger">Structured logger.</param>
    public StripeConnectionCheck(IStripeApi api, bool webhookConfigured, ILogger logger)
    {
        _api = api;
        _webhookConfigured = webhookConfigured;
        _logger = logger;
    }

    /// <summary>Gets the report for a secret key that is missing or is not a secret or restricted key.</summary>
    public static PluginStatusReport KeyRefused { get; } =
        new(PluginHealth.Unavailable, "The secret key is not set, or it is not a secret (sk_) or restricted (rk_) key.");

    /// <summary>Checks the key and the account.</summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The report: healthy when the account takes payments and events can be verified.</returns>
    public async Task<PluginStatusReport> RunAsync(CancellationToken ct)
    {
        StripeAccount account;
        try
        {
            account = await _api.GetAccountAsync(ct);
        }
        catch (StripeApiException ex)
        {
            _logger.LogWarning("The Stripe connection check failed with HTTP status {Status}", ex.HttpStatus);
            return ex.HttpStatus switch
            {
                UnauthorizedStatus => new PluginStatusReport(PluginHealth.Unavailable, "Stripe does not accept the secret key."),
                ForbiddenStatus => new PluginStatusReport(
                    PluginHealth.Degraded, "The key is accepted but may not read the account, so its permissions could not be checked."),
                _ => new PluginStatusReport(PluginHealth.Unavailable, "Stripe could not be reached or answered with an error."),
            };
        }

        if (!account.ChargesEnabled)
        {
            return new PluginStatusReport(PluginHealth.Degraded, "The Stripe account cannot take payments yet.");
        }

        return _webhookConfigured
            ? new PluginStatusReport(PluginHealth.Healthy, "Connected to Stripe.")
            : new PluginStatusReport(PluginHealth.Degraded, "Connected, but webhook_secret is not set, so Stripe events are not verified.");
    }
}
