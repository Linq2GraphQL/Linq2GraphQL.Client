using System.Buffers;
using System.Text;

namespace Linq2GraphQL.Client.Common;

/// <summary>
///     A response body in a buffer rented from <see cref="ArrayPool{T}.Shared" />, so a large body does not
///     allocate on the large object heap. Parse it before <see cref="Dispose" />: the buffer goes back to the pool.
/// </summary>
internal sealed class ResponseBuffer : IDisposable
{
    private const int DefaultSize = 16 * 1024;
    private const int MaxInitialSize = 1024 * 1024;

    private byte[] buffer;
    private int length;

    private ResponseBuffer(byte[] buffer)
    {
        this.buffer = buffer;
    }

    public ReadOnlySpan<byte> Span => buffer.AsSpan(0, length);

    public static async Task<ResponseBuffer> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var expected = content.Headers.ContentLength;
        var result = new ResponseBuffer(ArrayPool<byte>.Shared.Rent(
            expected > 0 ? (int)Math.Min(expected.Value + 1, MaxInitialSize) : DefaultSize));

        try
        {
            await using var stream = await content.ReadAsStreamAsync(cancellationToken);
            int read;
            while ((read = await stream.ReadAsync(result.buffer.AsMemory(result.length), cancellationToken)) > 0)
            {
                result.length += read;
                if (result.length == result.buffer.Length)
                {
                    result.Grow();
                }
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public static ResponseBuffer FromString(string text)
    {
        var result = new ResponseBuffer(ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetByteCount(text)));
        result.length = Encoding.UTF8.GetBytes(text, result.buffer);
        return result;
    }

    private void Grow()
    {
        if (buffer.Length >= Array.MaxLength)
        {
            throw new IOException("The response body is too large to read into memory.");
        }

        var larger = ArrayPool<byte>.Shared.Rent((int)Math.Min(buffer.Length * 2L, Array.MaxLength));
        Span.CopyTo(larger);
        ReturnCleared(buffer, length);
        buffer = larger;
    }

    public void Dispose()
    {
        if (buffer != null)
        {
            ReturnCleared(buffer, length);
            buffer = null;
        }
    }

    private static void ReturnCleared(byte[] rented, int used)
    {
        rented.AsSpan(0, used).Clear();
        ArrayPool<byte>.Shared.Return(rented);
    }
}
