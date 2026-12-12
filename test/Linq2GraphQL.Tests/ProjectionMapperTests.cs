using Linq2GraphQL.Client.Common;

namespace Linq2GraphQL.Tests;

public class ProjectionMapperTests
{
    [Fact]
    public void Invoke_CompilesAfterRepeatedRuns_WithTheSameResults()
    {
        var mapper = new ProjectionMapper<string, int>(text => text.Length * 2);

        Assert.Equal(6, mapper.Invoke("abc"));

        for (var i = 0; i < 10_000_000 && !mapper.IsCompiled; i++)
        {
            mapper.Invoke("abc");
        }

        Assert.True(mapper.IsCompiled);
        Assert.Equal(8, mapper.Invoke("abcd"));
    }

    [Fact]
    public void Invoke_WithALargeResponse_CompilesBeforeTheFirstRun()
    {
        var mapper = new ProjectionMapper<string, int>(text => text.Length * 2);

        Assert.Equal(6, mapper.Invoke("abc", ProjectionMapper<string, int>.CompileAtResponseLength));

        Assert.True(mapper.IsCompiled);
    }
}
