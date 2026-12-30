using System.Net;
using System.Text;
using System.Text.Json;
using API.Functions.Users;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using Services.Database;
using Services.Organisations;
using Services.Users;
using Shared.Organisations;
using Shared.Users;

namespace Tests;

[TestFixture]
public sealed class UserFunctionsTests
{
    [Test]
    public async Task Crud_ValidUser_PersistsOrganisationAndReturnsAllOperations()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        await context.SaveChangesAsync();
        var registry = new AccountUserRegistry(new EfAccountUserRepository(context), new EfOrganisationRepository(context));
        var user = "{\"id\":\"user-1\",\"email\":\"user@example.com\",\"organisationId\":\"team\"}";
        Assert.That((await new CreateUser(registry).Run(Request(user), default)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using (var listed = JsonDocument.Parse(await Body(await new ListUsers(registry).Run(Request(), default))))
            Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
        Assert.That((await new GetUser(registry).Run(Request(), "user-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        const string changed = "{\"id\":\"user-1\",\"email\":\"new@example.com\",\"organisationId\":\"team\"}";
        Assert.That((await new UpdateUser(registry).Run(Request(changed), "user-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await new DeleteUser(registry).Run(Request(), "user-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await new GetUser(registry).Run(Request(), "user-1", default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_UserWithUnknownOrganisation_ReturnsBadRequest()
    {
        await using var context = new DatabaseContext(Options());
        var registry = new AccountUserRegistry(new EfAccountUserRepository(context), new EfOrganisationRepository(context));
        var response = await new CreateUser(registry).Run(Request("{\"id\":\"u\",\"email\":\"u@example.com\",\"organisationId\":\"missing\"}"), default);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Create_DuplicateEmailIgnoringCase_ReturnsConflict()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        await context.SaveChangesAsync();
        var registry = new AccountUserRegistry(new EfAccountUserRepository(context), new EfOrganisationRepository(context));
        var create = new CreateUser(registry);

        Assert.That((await create.Run(Request("{\"id\":\"first\",\"email\":\"user@example.com\",\"organisationId\":\"team\"}"), default)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var response = await create.Run(Request("{\"id\":\"second\",\"email\":\"USER@example.com\",\"organisationId\":\"team\"}"), default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task Update_DuplicateEmailIgnoringCase_ReturnsConflictAndKeepsOriginalEmail()
    {
        await using var context = new DatabaseContext(Options());
        context.Organisations.Add(new Organisation
        {
            Id = "team",
            AzureDevOpsOrganisationUrl = "https://dev.azure.com/team"
        });
        context.Users.AddRange(new AccountUser
        {
            Id = "first",
            Email = "user@example.com",
            OrganisationId = "team"
        }, new AccountUser
        {
            Id = "second",
            Email = "other@example.com",
            OrganisationId = "team"
        });
        await context.SaveChangesAsync();
        var registry = new AccountUserRegistry(new EfAccountUserRepository(context), new EfOrganisationRepository(context));
        const string changed = "{\"id\":\"second\",\"email\":\"USER@example.com\",\"organisationId\":\"team\"}";

        var response = await new UpdateUser(registry).Run(Request(changed), "second", default);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await registry.FindAsync("second", default))!.Email, Is.EqualTo("other@example.com"));
    }

    private static DbContextOptions<DatabaseContext> Options() => new DbContextOptionsBuilder<DatabaseContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private static async Task<string> Body(HttpResponseData response)
    {
        response.Body.Position = 0;
        using var reader = new StreamReader(response.Body);

        return await reader.ReadToEndAsync();
    }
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
}
