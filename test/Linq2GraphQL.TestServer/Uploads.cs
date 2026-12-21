using System.Security.Cryptography;

namespace Linq2GraphQL.TestServer;

/// <summary>What the server received for one uploaded file.</summary>
public class UploadedFile
{
    public string Name { get; set; }
    public string ContentType { get; set; }
    public long Size { get; set; }
    public string Sha256 { get; set; }

    public static async Task<UploadedFile> ReadAsync(IFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        return new UploadedFile
        {
            Name = file.Name,
            ContentType = file.ContentType,
            Size = bytes.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes))
        };
    }
}

/// <summary>Files inside an input object.</summary>
public class AttachmentsInput
{
    public string Title { get; set; }
    public List<IFile> Files { get; set; }
}

public class CatInput
{
    public string Name { get; set; }
    public int Lives { get; set; }
}

public class DogInput
{
    public string Name { get; set; }
    public bool GoodBoy { get; set; }
}

/// <summary>A @oneOf input: exactly one of its fields is set.</summary>
[OneOf]
public class PetInput
{
    public CatInput Cat { get; set; }
    public DogInput Dog { get; set; }
    public string Fish { get; set; }
}
