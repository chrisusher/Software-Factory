using System.Net;
using System.Text;
using System.Text.Json;
using API.Functions.Organisations;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Moq;
using NUnit.Framework;
using Services.Database;
using Services.Organisations;
using Shared.Organisations;

namespace Tests;

[TestFixture]
public sealed class OrganisationFunctionsTests
{
    [Test]
    public async Task Crud_ValidOrganisation_PersistsAndReturnsAllOperations()
    {
        await using var context = new DatabaseContext(Options());
        var registry = new OrganisationRegistry(new EfOrganisationRepository(context));
        var create = new CreateOrganisation(registry);
        var list = new ListOrganisations(registry);
        var get = new GetOrganisation(registry);
        var update = new UpdateOrganisation(registry);
        var delete = new DeleteOrganisation(registry);
        const string initial = "{\"id\":\"chrisusher\",\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/chrisusher\"}";

        var created = await create.Run(Request(initial), default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var listed = await list.Run(Request(), default);
        using (var json = Read(listed))
        {
            Assert.That(json.RootElement.GetArrayLength(), Is.EqualTo(1));
        }

        var read = await get.Run(Request(), "chrisusher", default);
        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        const string changed = "{\"id\":\"chrisusher\",\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/newname\"}";
        Assert.That((await update.Run(Request(changed), "chrisusher", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await get.Run(Request(), "chrisusher", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await delete.Run(Request(), "chrisusher", default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(Request(), "chrisusher", default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [TestCase("{\"id\":\"bad/id\",\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/team\"}")]
    [TestCase("{\"id\":\"team\",\"azureDevOpsOrganisationUrl\":\"http://dev.azure.com/team\"}")]
    [TestCase("{\"id\":\"team\",\"azureDevOpsOrganisationUrl\":\"https://example.com/team\"}")]
    public async Task Create_InvalidOrganisation_ReturnsBadRequest(string body)
    {
        await using var context = new DatabaseContext(Options());
        var response = await new CreateOrganisation(new OrganisationRegistry(new EfOrganisationRepository(context))).Run(Request(body), default);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Create_DuplicateOrganisation_ReturnsConflict()
    {
        await using var context = new DatabaseContext(Options());
        var function = new CreateOrganisation(new OrganisationRegistry(new EfOrganisationRepository(context)));
        const string body = "{\"id\":\"team\",\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/team\"}";
        await function.Run(Request(body), default);
        Assert.That((await function.Run(Request(body), default)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task Update_NullOrganisationId_ReturnsBadRequest()
    {
        await using var context = new DatabaseContext(Options());
        var function = new UpdateOrganisation(new OrganisationRegistry(new EfOrganisationRepository(context)));
        const string body = "{\"id\":null,\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/team\"}";

        var response = await function.Run(Request(body), "team", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public void CosmosModel_Organisation_UsesIdContainerAndPartitionKey()
    {
        using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "test").Options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Organisation))!;
        Assert.Multiple(() =>
        {
            Assert.That(entity.GetContainer(), Is.EqualTo("Organisations"));
            Assert.That(entity.GetPartitionKeyPropertyNames(), Is.EqualTo(new[] { nameof(Organisation.Id) }));
            Assert.That(entity.FindProperty(nameof(Organisation.Id))!.GetJsonPropertyName(), Is.EqualTo("id"));
            Assert.That(entity.FindProperty(nameof(Organisation.AzureDevOpsOrganisationUrl))!.GetJsonPropertyName(), Is.EqualTo(nameof(Organisation.AzureDevOpsOrganisationUrl)));
        });
    }

    private static DbContextOptions<DatabaseContext> Options() =>
        new DbContextOptionsBuilder<DatabaseContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private static HttpRequestData Request(string body = "")
    {
        var context = Mock.Of<FunctionContext>();
        var response = new Mock<HttpResponseData>(context);
        response.SetupAllProperties();
        response.Object.Body = new MemoryStream();
        response.Object.Headers = new HttpHeadersCollection();
        var request = new Mock<HttpRequestData>(context);
        request.SetupGet(item => item.Body).Returns(new MemoryStream(Encoding.UTF8.GetBytes(body)));
        request.Setup(item => item.CreateResponse()).Returns(response.Object);

        return request.Object;
    }

    private static JsonDocument Read(HttpResponseData response)
    {
        response.Body.Position = 0;

        return JsonDocument.Parse(response.Body);
    }
}
