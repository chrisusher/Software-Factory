using System.Net;
using System.Text.Json;
using API.Functions.Repos;
using Microsoft.Azure.Cosmos;
using NUnit.Framework;
using Services.Repos;
using Services.Projects;
using Shared.Organisations;
using Shared.Projects;
using Shared.Repos;

namespace Tests;

public sealed partial class CosmosIntegrationTests
{
    [Test]
    public async Task Crud_Repo_StoresProviderInProjectPartition()
    {
        await using (var seed = NewContext())
        {
            seed.Organisations.Add(new Organisation
            {
                Id = "repo-team",
                AzureDevOpsOrganisationUrl = "https://dev.azure.com/repo-team"
            });
            seed.Projects.Add(new Project
            {
                Id = "repo-project",
                OrganisationId = "repo-team",
                AzureDevOpsProjectName = "Repo Project"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new RepoRegistry(new EfRepoRepository(context), new EfProjectRepository(context));
        var create = new CreateRepo(registry);
        var list = new ListRepos(registry);
        var get = new GetRepo(registry);
        var update = new UpdateRepo(registry);
        var delete = new DeleteRepo(registry);

        var created = await create.Run(FunctionTestResponses.Request(
            "{\"projectId\":\"repo-project\",\"provider\":\"ADO\"}"), "repo-project", default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var document = FunctionTestResponses.ReadJson(created);
        var id = document.RootElement.GetProperty("id").GetString()!;
        Assert.That(id, Does.Match("\\A[a-z0-9]{8}\\z"));

        using (var stored = await client!.GetContainer(databaseName, "Repos")
            .ReadItemStreamAsync(id, new PartitionKey("repo-project")))
        using (var storedJson = await JsonDocument.ParseAsync(stored.Content))
        {
            Assert.That(stored.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(storedJson.RootElement.GetProperty(nameof(Repo.ProjectId)).GetString(), Is.EqualTo("repo-project"));
            Assert.That(storedJson.RootElement.GetProperty(nameof(Repo.Provider)).GetString(), Is.EqualTo("ADO"));
        }

        using (var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), "repo-project", default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
        }

        Assert.That((await get.Run(FunctionTestResponses.Request(), "repo-project", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updated = await update.Run(FunctionTestResponses.Request(
            $"{{\"id\":\"{id}\",\"projectId\":\"repo-project\",\"provider\":\"GitHub\"}}"), "repo-project", id, default);
        Assert.That(updated.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using (var updatedStored = await client.GetContainer(databaseName, "Repos")
            .ReadItemStreamAsync(id, new PartitionKey("repo-project")))
        using (var updatedJson = await JsonDocument.ParseAsync(updatedStored.Content))
        {
            Assert.That(updatedStored.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(updatedJson.RootElement.GetProperty(nameof(Repo.Provider)).GetString(), Is.EqualTo("GitHub"));
        }

        Assert.That((await delete.Run(FunctionTestResponses.Request(), "repo-project", id, default)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));
    }

    [TestCase("{\"projectId\":\"repo-project\",\"provider\":\"Other\"}")]
    [TestCase("{\"projectId\":null,\"provider\":\"ADO\"}")]
    public async Task Create_InvalidRepo_ReturnsBadRequest(string body)
    {
        await using (var seed = NewContext())
        {
            seed.Projects.Add(new Project
            {
                Id = "repo-project",
                OrganisationId = "repo-team",
                AzureDevOpsProjectName = "Repo Project"
            });
            await seed.SaveChangesAsync();
        }

        await using var context = NewContext();
        var registry = new RepoRegistry(new EfRepoRepository(context), new EfProjectRepository(context));
        var response = await new CreateRepo(registry).Run(FunctionTestResponses.Request(body), "repo-project", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
