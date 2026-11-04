using Microsoft.Extensions.Logging;
using Innovayse.Hostpanel.Plugins.Stripe.Application;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>Presents a <see cref="CapturingLogger"/> as the typed logger the gateway asks for, so every message lands in one list.</summary>
public sealed class TypedLogger : ILogger<StripePaymentGateway>
{
    /// <summary>The logger that records the messages.</summary>
    private readonly CapturingLogger _inner;

    /// <summary>Initializes a new instance of the <see cref="TypedLogger"/> class.</summary>
    /// <param name="inner">The logger that records the messages.</param>
    public TypedLogger(CapturingLogger inner)
    {
        _inner = inner;
    }

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        return _inner.BeginScope(state);
    }

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => _inner.IsEnabled(logLevel);

    /// <inheritdoc/>
    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        _inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
