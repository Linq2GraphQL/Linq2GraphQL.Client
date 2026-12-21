using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Tests.Http;

public class UploadTests : IDisposable
{
    private readonly HttpTestServer server = new();

    public void Dispose()
    {
        server.Dispose();
    }

    private static string Sha256Hex(byte[] content)
    {
        return Convert.ToHexStringLower(SHA256.HashData(content));
    }

    /// <summary>The <c>map</c> part of the one multipart request sent.</summary>
    private Dictionary<string, List<string>> Map()
    {
        var request = Assert.Single(server.Recorder.Requests);
        var start = Regex.Match(request.Body, "name=\"?map\"?").Index;
        var json = request.Body[request.Body.IndexOf('{', start)..];
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        return JsonSerializer.Deserialize<Dictionary<string, List<string>>>(ref reader)!;
    }

    [Fact]
    public async Task FromStream_UploadsTheFile()
    {
        var content = Encoding.UTF8.GetBytes("hello world");
        using var stream = new MemoryStream(content);

        var result = await server.CreateClient().Mutation
            .UploadFile(GraphFile.FromStream(stream, "hello.txt", "text/plain"))
            .Select().ExecuteAsync();

        Assert.Equal("hello.txt", result.Name);
        Assert.Equal("text/plain", result.ContentType);
        Assert.Equal(content.Length, result.Size);
        Assert.Equal(Sha256Hex(content), result.Sha256);

        var request = Assert.Single(server.Recorder.Requests);
        Assert.Equal("multipart/form-data", request.ContentType);
        Assert.True(request.Preflight);
        Assert.True(stream.CanRead, "The caller's stream is not disposed.");
    }

    [Fact]
    public async Task FromBytes_UploadsTheFile_WithTheDefaultContentType()
    {
        var content = new byte[] { 1, 2, 3, 4 };

        var result = await server.CreateClient().Mutation.UploadFile(GraphFile.FromBytes(content, "data.bin"))
            .Select().ExecuteAsync();

        Assert.Equal("application/octet-stream", result.ContentType);
        Assert.Equal(Sha256Hex(content), result.Sha256);
    }

    [Fact]
    public async Task FromPath_UploadsTheFile_NamedAfterThePath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"upload-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(path, "from disk");
        try
        {
            var result = await server.CreateClient().Mutation.UploadFile(GraphFile.FromPath(path, "text/plain"))
                .Select().ExecuteAsync();

            Assert.Equal(Path.GetFileName(path), result.Name);
            Assert.Equal(Sha256Hex(Encoding.UTF8.GetBytes("from disk")), result.Sha256);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ListOfFiles_AreEachMapped()
    {
        var files = new List<GraphFile>
        {
            GraphFile.FromBytes([1], "a.bin"),
            GraphFile.FromBytes([2, 2], "b.bin")
        };

        var result = await server.CreateClient().Mutation.UploadFiles(files).Select().ExecuteAsync();

        Assert.Equal(["a.bin", "b.bin"], result.Select(f => f.Name));
        Assert.Equal([1L, 2L], result.Select(f => f.Size));
        var map = Map();
        Assert.Equal(2, map.Count);
        Assert.EndsWith(".0", map["0"].Single());
        Assert.EndsWith(".1", map["1"].Single());
    }

    [Fact]
    public async Task FilesInsideAnInputObject_AreMapped()
    {
        var input = new AttachmentsInput
        {
            Title = "Report",
            Files = [GraphFile.FromBytes([1, 2, 3], "report.pdf", "application/pdf")]
        };

        var result = await server.CreateClient().Mutation.UploadAttachments(input).Select().ExecuteAsync();

        Assert.Equal("report.pdf", Assert.Single(result).Name);
        var path = Assert.Single(Map()["0"]);
        Assert.Matches(@"^variables\.[A-Za-z0-9_]+\.files\.0$", path);
    }

    [Fact]
    public async Task TheSameFileTwice_IsSentOnce()
    {
        var file = GraphFile.FromBytes([7, 7, 7], "same.bin");

        var result = await server.CreateClient().Mutation.UploadFiles([file, file]).Select().ExecuteAsync();

        Assert.Equal(2, result.Count);
        Assert.All(result, f => Assert.Equal(3, f.Size));
        var map = Map();
        Assert.Equal(2, Assert.Single(map).Value.Count);
    }

    [Fact]
    public async Task Upload_IgnoresPersistedQueriesAndGet()
    {
        var client = server.CreateClient(new GraphClientOptions
        {
            PersistedQueries = PersistedQueryMode.Automatic, QueryHttpMethod = GraphHttpMethod.Get
        });

        var result = await client.Mutation.UploadFile(GraphFile.FromBytes([1], "a.bin")).Select().ExecuteAsync();

        Assert.Equal(1, result.Size);
        var request = Assert.Single(server.Recorder.Requests);
        Assert.Equal("POST", request.Method);
        Assert.DoesNotContain("persistedQuery", request.Body);
    }

    [Fact]
    public async Task BatchOfMutations_WithFiles_IsOneMultipartRequest()
    {
        UploadedFile? first = null;
        UploadedFile? second = null;

        await server.CreateClient().CreateBatch()
            .Query(c => c.Mutation.UploadFile(GraphFile.FromBytes([1], "one.bin")).Select()
                .OnResult(r => first = r))
            .Query(c => c.Mutation.UploadFile(GraphFile.FromBytes([2, 2], "two.bin")).Select()
                .OnResult(r => second = r))
            .ExecuteAsync();

        Assert.Equal("one.bin", first!.Name);
        Assert.Equal("two.bin", second!.Name);
        Assert.Equal(2, Map().Count);
    }

    [Fact]
    public void GraphFile_RequiresAFileName()
    {
        Assert.Throws<ArgumentException>(() => GraphFile.FromBytes([1], " "));
    }

    [Fact]
    public void GraphFile_SerializesAsNull()
    {
        Assert.Equal("null", JsonSerializer.Serialize(GraphFile.FromBytes([1], "a.bin")));
    }
}
