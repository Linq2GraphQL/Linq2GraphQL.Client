using Linq2GraphQL.Client.Common;

namespace Linq2GraphQL.Tests;

public class ResponseBufferTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_ReturnsTheWholeBody(bool withContentLength)
    {
        var body = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();
        var content = new StreamContent(new SmallReadsStream(body));
        content.Headers.ContentLength = withContentLength ? body.Length : null;

        using var buffer = await ResponseBuffer.ReadAsync(content, CancellationToken.None);

        Assert.True(buffer.Span.SequenceEqual(body));
    }

    [Fact]
    public async Task ReadAsync_ContentLengthLargerThanTheBody_ReturnsTheBody()
    {
        var body = "{\"data\":null}"u8.ToArray();
        var content = new StreamContent(new SmallReadsStream(body));
        content.Headers.ContentLength = 2_000_000_000;

        using var buffer = await ResponseBuffer.ReadAsync(content, CancellationToken.None);

        Assert.True(buffer.Span.SequenceEqual(body));
    }

    [Fact]
    public void FromString_ReturnsUtf8()
    {
        using var buffer = ResponseBuffer.FromString("{\"name\":\"Åsa\"}");

        Assert.True(buffer.Span.SequenceEqual("{\"name\":\"Åsa\"}"u8));
    }

    private sealed class SmallReadsStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 4096)], cancellationToken);
    }
}
