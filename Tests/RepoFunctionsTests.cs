using System.Net;
using API.Functions.Repos;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Services.Database;
using Services.Projects;
using Services.Repos;
using Shared.Enums;
using Shared.Organisations;
using Shared.Projects;

namespace Tests;

[TestFixture]
public sealed class RepoFunctionsTests
{
    [Test]
    public async Task Crud_ValidRepo_PersistsProviderInProjectPartition()
    {
        await using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        context.Projects.Add(new Project
        {
            Id = "project-1",
            OrganisationId = "team",
            AzureDevOpsProjectName = "Project"
        });
        await context.SaveChangesAsync();
        var registry = new RepoRegistry(new EfRepoRepository(context), new EfProjectRepository(context));
        var create = new CreateRepo(registry);
        var list = new ListRepos(registry);
        var get = new GetRepo(registry);
        var update = new UpdateRepo(registry);
        var delete = new DeleteRepo(registry);

        var created = await create.Run(FunctionTestResponses.Request("{\"projectId\":\"project-1\",\"provider\":\"ADO\"}"), "project-1", default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var body = FunctionTestResponses.ReadJson(created);
        var id = body.RootElement.GetProperty("id").GetString()!;
        Assert.That(body.RootElement.GetProperty("provider").GetString(), Is.EqualTo("ADO"));
        using (var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), "project-1", default)))
        {
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
        }

        Assert.That((await get.Run(FunctionTestResponses.Request(), "project-1", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updated = await update.Run(FunctionTestResponses.Request($"{{\"id\":\"{id}\",\"projectId\":\"project-1\",\"provider\":\"GitHub\"}}"), "project-1", id, default);
        Assert.That(updated.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var updatedBody = FunctionTestResponses.ReadJson(updated))
        {
            Assert.That(updatedBody.RootElement.GetProperty("provider").GetString(), Is.EqualTo("GitHub"));
        }

        Assert.That((await delete.Run(FunctionTestResponses.Request(), "project-1", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project-1", id, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [TestCase("{\"projectId\":\"project-1\",\"provider\":\"Other\"}")]
    [TestCase("{\"projectId\":null,\"provider\":\"ADO\"}")]
    public async Task Create_InvalidRepo_ReturnsBadRequest(string body)
    {
        await using var context = new DatabaseContext(new DbContextOptionsBuilder<DatabaseContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.Projects.Add(new Project
        {
            Id = "project-1",
            OrganisationId = "team",
            AzureDevOpsProjectName = "Project"
        });
        await context.SaveChangesAsync();
        var registry = new RepoRegistry(new EfRepoRepository(context), new EfProjectRepository(context));
        Assert.That((await new CreateRepo(registry).Run(FunctionTestResponses.Request(body), "project-1", default)).StatusCode,
            Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
