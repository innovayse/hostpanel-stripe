using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>
/// A stand-in for the host's plugin store with the optional expiring writes: it keeps values in memory, counts the
/// writes and remembers the time to live of the last one, so a test can tell a recorded event from a repeated one and
/// see that a record expires. It can also behave like a store whose key quota is full.
/// </summary>
public sealed class FakePluginStore : IPluginStoreAdvanced
{
    /// <summary>The values written so far, by key.</summary>
    private readonly Dictionary<string, string> _values = [];

    /// <summary>Gets the values written so far, by key.</summary>
    public IReadOnlyDictionary<string, string> Values => _values;

    /// <summary>Gets how many times a value was written.</summary>
    public int Writes { get; private set; }

    /// <summary>Gets the time to live of the last write that carried one; null when none did.</summary>
    public TimeSpan? LastTimeToLive { get; private set; }

    /// <summary>Gets or sets a value telling that a write of a new key is refused as past the quota.</summary>
    public bool QuotaFull { get; set; }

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
    public Task SetAsync(string key, string value, TimeSpan timeToLive, CancellationToken ct)
    {
        RefuseWhenFull(key);
        _values[key] = value;
        Writes++;
        LastTimeToLive = timeToLive;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<bool> RemoveAsync(string key, CancellationToken ct)
    {
        return Task.FromResult(_values.Remove(key));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<string>> ListKeysAsync(string prefix, int limit, CancellationToken ct)
    {
        IReadOnlyList<string> keys = _values.Keys
            .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Take(limit)
            .ToList();
        return Task.FromResult(keys);
    }

    /// <inheritdoc/>
    public Task<bool> SetIfAbsentAsync(string key, string value, TimeSpan? timeToLive, CancellationToken ct)
    {
        if (_values.ContainsKey(key))
        {
            return Task.FromResult(false);
        }

        RefuseWhenFull(key);
        _values[key] = value;
        Writes++;
        LastTimeToLive = timeToLive;
        return Task.FromResult(true);
    }

    /// <summary>Throws the quota exception of the SDK when the store is set to be full and the key is new.</summary>
    /// <param name="key">The key about to be written.</param>
    /// <exception cref="PluginStoreQuotaException">The store is full and the key is not stored yet.</exception>
    private void RefuseWhenFull(string key)
    {
        if (QuotaFull && !_values.ContainsKey(key))
        {
            throw new PluginStoreQuotaException();
        }
    }
}
