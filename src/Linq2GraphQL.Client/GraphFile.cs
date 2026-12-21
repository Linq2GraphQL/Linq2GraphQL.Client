using System.Collections;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Linq2GraphQL.Client;

/// <summary>
///     A file to upload, the value of a GraphQL <c>Upload</c> scalar. A request whose variables hold one is sent
///     as a multipart request under the GraphQL multipart request spec. Create one with
///     <see cref="FromStream" />, <see cref="FromBytes" /> or <see cref="FromPath" />.
/// </summary>
[JsonConverter(typeof(GraphFileConverter))]
public sealed class GraphFile
{
    private const string DefaultContentType = "application/octet-stream";

    private readonly Func<HttpContent> createContent;

    private GraphFile(string fileName, string contentType, Func<HttpContent> createContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        FileName = fileName;
        ContentType = string.IsNullOrWhiteSpace(contentType) ? DefaultContentType : contentType;
        this.createContent = createContent;
    }

    /// <summary>The file name sent with the file.</summary>
    public string FileName { get; }

    /// <summary>The media type sent with the file; <c>application/octet-stream</c> when none was given.</summary>
    public string ContentType { get; }

    /// <summary>
    ///     A file read from <paramref name="stream" />, from its current position. The caller owns the stream: the
    ///     client reads it once and does not dispose it, so a request with this file cannot be sent twice unless
    ///     the stream is rewound in between.
    /// </summary>
    public static GraphFile FromStream(Stream stream, string fileName, string contentType = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new GraphFile(fileName, contentType, () => new LeaveOpenStreamContent(stream));
    }

    /// <summary>A file with this content.</summary>
    public static GraphFile FromBytes(byte[] content, string fileName, string contentType = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new GraphFile(fileName, contentType, () => new ByteArrayContent(content));
    }

    /// <summary>
    ///     The file at <paramref name="path" />, opened when the request is sent and closed after. The file name
    ///     sent is the path's file name.
    /// </summary>
    public static GraphFile FromPath(string path, string contentType = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new GraphFile(Path.GetFileName(path), contentType,
            () => new StreamContent(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan)));
    }

    internal HttpContent CreateContent()
    {
        var content = createContent();
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(ContentType);
        return content;
    }

    /// <summary>Sends a stream without disposing it: the caller that passed it in owns it.</summary>
    private sealed class LeaveOpenStreamContent(Stream stream) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream target, TransportContext context)
        {
            return stream.CopyToAsync(target);
        }

        protected override Task SerializeToStreamAsync(Stream target, TransportContext context,
            CancellationToken cancellationToken)
        {
            return stream.CopyToAsync(target, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            if (stream.CanSeek)
            {
                length = stream.Length - stream.Position;
                return true;
            }

            length = 0;
            return false;
        }
    }
}

/// <summary>
///     Writes a <see cref="GraphFile" /> as <c>null</c>: in a multipart request the file goes in its own part, and
///     the <c>map</c> part says which variable it belongs in.
/// </summary>
public sealed class GraphFileConverter : JsonConverter<GraphFile>
{
    public override GraphFile Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        throw new NotSupportedException("A GraphFile is only sent, never read from a response.");
    }

    public override void Write(Utf8JsonWriter writer, GraphFile value, JsonSerializerOptions options)
    {
        writer.WriteNullValue();
    }
}

/// <summary>Finds the files in a request's variables, with the path the multipart <c>map</c> gives each.</summary>
internal static class GraphFileCollector
{
    /// <summary>
    ///     Each distinct file in <paramref name="variables" /> (by reference) with every path it is used at, such
    ///     as <c>variables.input.attachments.1</c>, in the order they are found. Empty when there are none.
    /// </summary>
    internal static List<(GraphFile File, List<string> Paths)> Collect(Dictionary<string, object> variables)
    {
        var found = new List<(GraphFile File, List<string> Paths)>();
        if (variables == null)
        {
            return found;
        }

        foreach (var (name, value) in variables)
        {
            Walk(value, "variables." + name, found, 0);
        }

        return found;
    }

    /// <summary>Whether <paramref name="variables" /> hold a file anywhere.</summary>
    internal static bool ContainsFiles(Dictionary<string, object> variables)
    {
        return Collect(variables).Count > 0;
    }

    private const int MaxDepth = 64;

    private static void Walk(object value, string path, List<(GraphFile File, List<string> Paths)> found, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        switch (value)
        {
            case null:
            case string:
                return;
            case GraphFile file:
                var index = found.FindIndex(entry => ReferenceEquals(entry.File, file));
                if (index < 0)
                {
                    found.Add((file, [path]));
                }
                else
                {
                    found[index].Paths.Add(path);
                }

                return;
            case GraphInputBase input:
                foreach (var (name, fieldValue) in input.GetValues())
                {
                    Walk(fieldValue, path + "." + name, found, depth + 1);
                }

                return;
            case Array array when array.GetType().GetElementType() is { IsPrimitive: true }:
                return;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                {
                    Walk(entry.Value, path + "." + entry.Key, found, depth + 1);
                }

                return;
            case IEnumerable list:
                var position = 0;
                foreach (var item in list)
                {
                    Walk(item, path + "." + position++, found, depth + 1);
                }

                return;
        }
    }
}
