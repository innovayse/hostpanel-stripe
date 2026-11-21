using Hostpanel.Sdk.Plugins.Host;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>
/// A host that can be asked to read an order: it records every gateway order id it was asked about, and can be made to
/// refuse the request, as a host that fails would.
/// </summary>
public sealed class RecordingPaymentHost : FakePluginHost, IPluginHostPaymentApi
{
    /// <summary>The ids of the orders the host was asked to read, in order.</summary>
    private readonly List<string> _requested = [];

    /// <summary>Gets the ids of the orders the host was asked to read, in order.</summary>
    public IReadOnlyList<string> Requested => _requested;

    /// <summary>Gets or sets the exception every request raises; null lets a request succeed.</summary>
    public Exception? Failure { get; set; }

    /// <inheritdoc/>
    public Task RequestOrderReadAsync(string gatewayOrderId, CancellationToken ct)
    {
        _requested.Add(gatewayOrderId);
        return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
    }
}
