namespace Linq2GraphQL.Client.Subscriptions;

/// <summary>
///     Stream decorator that fails a read with an IOException once no bytes have
///     arrived within the idle timeout. Each read gets its own timer that runs only while
///     that read waits for data, so keep-alives (including WHATWG <c>:</c> comments, which
///     the SSE parser consumes invisibly) keep the stream alive, and time the consumer spends
///     between reads (processing an event, waiting for a thread) never counts as idle.
/// </summary>
internal sealed class IdleTimeoutStream : Stream
{
    private readonly Stream inner;
    private readonly TimeSpan idleTimeout;
    private readonly TimeProvider timeProvider;
    private bool disposed;

    /// <param name="inner">The response stream to read from.</param>
    /// <param name="idleTimeout">How long a read may wait for data before the stream fails.</param>
    /// <param name="timeProvider">Clock driving the idle timer; <see cref="TimeProvider.System" /> when null.
    /// Tests pass a fake provider so the timer only advances when they say so.</param>
    internal IdleTimeoutStream(Stream inner, TimeSpan idleTimeout, TimeProvider timeProvider = null)
    {
        if (idleTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(idleTimeout), "Idle timeout must be positive.");
        }

        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        this.idleTimeout = idleTimeout;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        // A fresh timer per read, disposed when the read completes: it runs only while waiting
        // for data, and a timer that fired during a read which still returned bytes cannot leak
        // into the next read (a CancellationTokenSource cannot be reset once cancelled).
        // The timer source is bound to the TimeProvider (a linked source cannot be), then linked
        // with the caller's token for the read itself.
        using var timerCts = new CancellationTokenSource(idleTimeout, timeProvider);
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timerCts.Token);

        try
        {
            return await inner.ReadAsync(buffer, readCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            timerCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // The idle timer fired and the caller did not cancel, so no bytes arrived within the
            // window: the connection is dead. An OperationCanceledException the inner stream
            // raised on its own propagates unchanged.
            throw new IOException($"SSE idle timeout: no data received within {FormatTimeout(idleTimeout)}.");
        }
    }

    /// <summary>
    ///     Whole seconds as "N s", anything else as "N ms" - never rounds up (750 ms is not "1s");
    ///     a positive timeout under 1 ms is "&lt;1 ms", not "0 s". Expects a positive timeout, as
    ///     the constructor enforces.
    /// </summary>
    internal static string FormatTimeout(TimeSpan timeout)
    {
        var milliseconds = (long)timeout.TotalMilliseconds;
        if (milliseconds == 0)
        {
            return "<1 ms";
        }

        return milliseconds % 1000 == 0
            ? FormattableString.Invariant($"{milliseconds / 1000} s")
            : FormattableString.Invariant($"{milliseconds} ms");
    }

    public override void Flush() => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref disposed, true))
        {
            return;
        }

        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, true))
        {
            return;
        }

        await inner.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
