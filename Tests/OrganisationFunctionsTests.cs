using System.Net;
using System.Text.Json;
using API.Functions.Organisations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NUnit.Framework;
using Services.Database;
using Services.Organisations;
using Shared.Organisations;

namespace Tests;

public sealed partial class CosmosIntegrationTests
{
    [Test]
    public async Task Crud_ValidOrganisation_PersistsAndReturnsAllOperations()
    {
        await using var context = NewContext();
        var registry = new OrganisationRegistry(new EfOrganisationRepository(context));
        var create = new CreateOrganisation(registry);
        var list = new ListOrganisations(registry);
        var get = new GetOrganisation(registry);
        var update = new UpdateOrganisation(registry);
        var delete = new DeleteOrganisation(registry);
        const string initial = "{\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/chrisusher\"}";

        var created = await create.Run(FunctionTestResponses.Request(initial), default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var createdDocument = FunctionTestResponses.ReadJson(created);
        var organisationId = createdDocument.RootElement.GetProperty("id").GetString()!;
        Assert.That(organisationId, Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        var listed = await list.Run(FunctionTestResponses.Request(), default);
        using (var json = FunctionTestResponses.ReadJson(listed))
        {
            Assert.That(json.RootElement.GetArrayLength(), Is.EqualTo(1));
        }

        var read = await get.Run(FunctionTestResponses.Request(), organisationId, default);
        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var changed = $"{{\"id\":\"{organisationId}\",\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/newname\"}}";
        Assert.That((await update.Run(FunctionTestResponses.Request(changed), organisationId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await get.Run(FunctionTestResponses.Request(), organisationId, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await delete.Run(FunctionTestResponses.Request(), organisationId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), organisationId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [TestCase("{\"azureDevOpsOrganisationUrl\":\"http://dev.azure.com/team\"}")]
    [TestCase("{\"azureDevOpsOrganisationUrl\":\"https://example.com/team\"}")]
    public async Task Create_InvalidOrganisation_ReturnsBadRequest(string body)
    {
        await using var context = NewContext();
        var response = await new CreateOrganisation(new OrganisationRegistry(new EfOrganisationRepository(context))).Run(FunctionTestResponses.Request(body), default);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Create_Organisation_IgnoresSuppliedId()
    {
        await using var context = NewContext();
        var function = new CreateOrganisation(new OrganisationRegistry(new EfOrganisationRepository(context)));
        const string body = "{\"id\":\"team-123\",\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/team\"}";
        using var first = FunctionTestResponses.ReadJson(await function.Run(FunctionTestResponses.Request(body), default));
        using var second = FunctionTestResponses.ReadJson(await function.Run(FunctionTestResponses.Request(body), default));
        Assert.That(first.RootElement.GetProperty("id").GetString(), Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        Assert.That(second.RootElement.GetProperty("id").GetString(), Does.Match("\\A[A-Za-z0-9]{8}\\z"));
        Assert.That(second.RootElement.GetProperty("id").GetString(), Is.Not.EqualTo(first.RootElement.GetProperty("id").GetString()));
    }

    [Test]
    public async Task UpdateOrganisation_NullOrganisationId_ReturnsBadRequest()
    {
        await using var context = NewContext();
        var function = new UpdateOrganisation(new OrganisationRegistry(new EfOrganisationRepository(context)));
        const string body = "{\"id\":null,\"azureDevOpsOrganisationUrl\":\"https://dev.azure.com/team\"}";

        var response = await function.Run(FunctionTestResponses.Request(body), "team1234", default);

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
}
