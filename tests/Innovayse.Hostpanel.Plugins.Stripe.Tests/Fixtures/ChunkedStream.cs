namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

/// <summary>
/// A read-only stream that makes up a body of a given size as it is read and counts what it handed out, so a test can
/// tell how much of an answer the plugin pulled off the wire. It has no length, like a chunked answer.
/// </summary>
public sealed class ChunkedStream : Stream
{
    /// <summary>The size of the body this stream stands for, in bytes.</summary>
    private readonly long _total;

    /// <summary>Initializes a new instance of the <see cref="ChunkedStream"/> class.</summary>
    /// <param name="total">The size of the body, in bytes.</param>
    public ChunkedStream(long total)
    {
        _total = total;
    }

    /// <summary>Gets how many bytes have been read from the stream.</summary>
    public long Produced { get; private set; }

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        return Fill(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        return Fill(buffer);
    }

    /// <inheritdoc/>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(Fill(buffer.Span));
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    /// <summary>Fills a buffer with as much of the rest of the body as fits.</summary>
    /// <param name="target">The buffer.</param>
    /// <returns>How many bytes were written; zero at the end of the body.</returns>
    private int Fill(Span<byte> target)
    {
        var count = (int)Math.Min(target.Length, _total - Produced);
        target[..count].Fill((byte)'x');
        Produced += count;
        return count;
    }
}
