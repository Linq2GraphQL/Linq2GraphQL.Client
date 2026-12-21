using System.Text.Json;
using Linq2GraphQL.Client;
using Linq2GraphQL.TestClient;

namespace Linq2GraphQL.Tests.Http;

public class OneOfInputTests : IDisposable
{
    private readonly HttpTestServer server = new();

    public void Dispose()
    {
        server.Dispose();
    }

    [Fact]
    public async Task Factory_SetsOneField_AndTheServerAcceptsIt()
    {
        var result = await server.CreateClient().Mutation
            .DescribePet(PetInput.FromCat(new CatInput { Name = "Misse", Lives = 9 }))
            .Select().ExecuteAsync();

        Assert.Equal("Cat Misse with 9 lives", result);
    }

    [Fact]
    public async Task Initializer_WithOneField_IsSent()
    {
        var result = await server.CreateClient().Mutation.DescribePet(new PetInput { Fish = "Nemo" })
            .Select().ExecuteAsync();

        Assert.Equal("Fish Nemo", result);
    }

    [Fact]
    public void SettingASecondField_Throws_NamingBoth()
    {
        var pet = PetInput.FromFish("Nemo");

        var exception = Assert.Throws<InvalidOperationException>(() => pet.Dog = new DogInput { Name = "Fido" });

        Assert.Contains("fish", exception.Message);
        Assert.Contains("dog", exception.Message);
    }

    [Fact]
    public void SettingTheSameFieldAgain_ReplacesIt()
    {
        var pet = PetInput.FromFish("Nemo");

        pet.Fish = "Dory";

        Assert.Equal("Dory", pet.Fish);
    }

    [Fact]
    public void SettingNull_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new PetInput { Fish = null });
    }

    [Fact]
    public void SerializingWithNoFieldSet_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(new PetInput()));
    }

    [Fact]
    public void OneOfClass_IsMarked()
    {
        Assert.True(typeof(PetInput).IsDefined(typeof(GraphQLOneOfAttribute), false));
        Assert.False(typeof(CatInput).IsDefined(typeof(GraphQLOneOfAttribute), false));
    }
}
