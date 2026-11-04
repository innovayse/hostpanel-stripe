using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>A stand-in for the host's plugin store: it keeps values in memory and counts the writes, so a test can tell a recorded event from a repeated one.</summary>
public sealed class FakePluginStore : IPluginStore
{
    /// <summary>The values written so far, by key.</summary>
    private readonly Dictionary<string, string> _values = [];

    /// <summary>Gets the values written so far, by key.</summary>
    public IReadOnlyDictionary<string, string> Values => _values;

    /// <summary>Gets how many times a value was written.</summary>
    public int Writes { get; private set; }

    /// <inheritdoc/>
    public Task<string?> GetAsync(string key, CancellationToken ct)
    {
        return Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);
    }

    /// <inheritdoc/>
    public Task SetAsync(string key, string value, CancellationToken ct)
    {
        _values[key] = value;
        Writes++;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<bool> RemoveAsync(string key, CancellationToken ct)
    {
        return Task.FromResult(_values.Remove(key));
    }
}
