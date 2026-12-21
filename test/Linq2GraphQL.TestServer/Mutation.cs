using HotChocolate.Subscriptions;
using Linq2GraphQL.TestServer.Models;

namespace Linq2GraphQL.TestServer;

[MutationType]
public class Mutation
{
    public string SetName(string name)
    {
        return "New Name is: " + name;
    }

    public async Task<Customer> AddCustomer(Customer customer, [Service] ITopicEventSender sender)
    {
        //This is where we should do the actual work


        customer.Orders = new List<Order> { new(customer) { OrderDate = DateTimeOffset.Now } };

        //Send a subscription
        await sender.SendAsync(nameof(Subscription.CustomerAdded), customer);


        //Send a subscription with a dynamic topic
        await sender.SendAsync(customer.CustomerName, customer);

        return customer;
    }

    public Task<UploadedFile> UploadFile(IFile file, CancellationToken cancellationToken)
    {
        return UploadedFile.ReadAsync(file, cancellationToken);
    }

    public async Task<List<UploadedFile>> UploadFiles(List<IFile> files, CancellationToken cancellationToken)
    {
        var result = new List<UploadedFile>();
        foreach (var file in files)
        {
            result.Add(await UploadedFile.ReadAsync(file, cancellationToken));
        }

        return result;
    }

    public async Task<List<UploadedFile>> UploadAttachments(AttachmentsInput input,
        CancellationToken cancellationToken)
    {
        return await UploadFiles(input.Files, cancellationToken);
    }

    public string DescribePet(PetInput pet)
    {
        if (pet.Cat != null)
        {
            return $"Cat {pet.Cat.Name} with {pet.Cat.Lives} lives";
        }

        if (pet.Dog != null)
        {
            return $"Dog {pet.Dog.Name}, good boy: {pet.Dog.GoodBoy}";
        }

        return $"Fish {pet.Fish}";
    }
}
