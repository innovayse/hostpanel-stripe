namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>A clock that always reads the same instant, so a signature timestamp can be placed exactly inside or outside the tolerance.</summary>
public sealed class FixedTimeProvider : TimeProvider
{
    /// <summary>The instant the clock reads.</summary>
    private readonly DateTimeOffset _now;

    /// <summary>Initializes a new instance of the <see cref="FixedTimeProvider"/> class.</summary>
    /// <param name="now">The instant the clock reads.</param>
    public FixedTimeProvider(DateTimeOffset now)
    {
        _now = now;
    }

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => _now;
}
