using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using API.Functions.Projects;
using Moq;
using NUnit.Framework;
using Services.Projects;
using Shared.Interfaces;
using Shared.Projects;

namespace Tests;

[TestFixture]
public sealed class ProjectMemoryFunctionsTests
{
    [Test]
    public async Task Create_ListAndGet_RoundTripMemoryForOwningProject()
    {
        var repository = new MemoryRepository();
        var registry = Registry(repository, "project1", "project2");
        var create = new CreateProjectMemory(registry);
        var list = new ListProjectMemories(registry);
        var get = new GetProjectMemory(registry);
        const string markdown = "# Notes\n\nKeep this body exactly.\n";

        var created = await create.Run(FunctionTestResponses.Request("""{"categories":["architecture","review"],"description":"Useful notes","markdown":"# Notes\n\nKeep this body exactly.\n","id":"client-id"}"""), "project1", default);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var createdJson = FunctionTestResponses.ReadJson(created);
        var memoryId = createdJson.RootElement.GetProperty("id").GetString()!;

        Assert.Multiple(() =>
        {
            Assert.That(memoryId, Does.Match("\\A[a-z0-9]{8}\\z"));
            Assert.That(createdJson.RootElement.GetProperty("projectId").GetString(), Is.EqualTo("project1"));
            Assert.That(createdJson.RootElement.GetProperty("categories").EnumerateArray().Select(item => item.GetString()), Is.EqualTo(new[] { "architecture", "review" }));
            Assert.That(createdJson.RootElement.GetProperty("description").GetString(), Is.EqualTo("Useful notes"));
            Assert.That(createdJson.RootElement.GetProperty("markdown").GetString(), Is.EqualTo(markdown));
            Assert.That(createdJson.RootElement.GetProperty("createdAt").GetDateTime().Kind, Is.EqualTo(DateTimeKind.Utc));
        });

        using var listed = FunctionTestResponses.ReadJson(await list.Run(FunctionTestResponses.Request(), "project1", default));
        Assert.That(listed.RootElement.GetArrayLength(), Is.EqualTo(1));
        using var retrieved = FunctionTestResponses.ReadJson(await get.Run(FunctionTestResponses.Request(), "project1", memoryId, default));
        Assert.That(retrieved.RootElement.GetProperty("markdown").GetString(), Is.EqualTo(markdown));
        Assert.That((await get.Run(FunctionTestResponses.Request(), "project2", memoryId, default)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [TestCase("{", HttpStatusCode.BadRequest)]
    [TestCase("null", HttpStatusCode.BadRequest)]
    [TestCase("{}", HttpStatusCode.BadRequest)]
    [TestCase("{\"categories\":[],\"description\":\"desc\",\"markdown\":\"body\"}", HttpStatusCode.BadRequest)]
    [TestCase("{\"categories\":[\"same\",\"same\"],\"description\":\"desc\",\"markdown\":\"body\"}", HttpStatusCode.BadRequest)]
    public async Task Create_InvalidInput_ReturnsBadRequest(string body, HttpStatusCode expected)
    {
        var repository = new MemoryRepository();
        var response = await new CreateProjectMemory(Registry(repository, "project1"))
            .Run(FunctionTestResponses.Request(body), "project1", default);

        Assert.That(response.StatusCode, Is.EqualTo(expected));
        Assert.That(repository.Items, Is.Empty);
    }

    [Test]
    public async Task CreateAndReads_MissingProject_ReturnNotFound()
    {
        var repository = new MemoryRepository();
        var registry = Registry(repository);
        const string body = "{\"categories\":[\"notes\"],\"description\":\"desc\",\"markdown\":\"body\"}";
        var create = await new CreateProjectMemory(registry).Run(FunctionTestResponses.Request(body), "missing", default);

        Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await new ListProjectMemories(registry).Run(FunctionTestResponses.Request(), "missing", default)).StatusCode,
            Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await new GetProjectMemory(registry).Run(FunctionTestResponses.Request(), "missing", "memory01", default)).StatusCode,
            Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_BlobWriteFailure_PropagatesStorageFailure()
    {
        var projects = ProjectRepository("project1");
        var registry = new ProjectMemoryRegistry(projects.Object, new FailingRepository(), TimeProvider.System);
        const string body = "{\"categories\":[\"notes\"],\"description\":\"desc\",\"markdown\":\"body\"}";

        Assert.ThrowsAsync<IOException>(async () =>
            await new CreateProjectMemory(registry).Run(FunctionTestResponses.Request(body), "project1", default));
    }

    [Test]
    public void Markdown_FrontMatterRoundTripsMetadataAndExactBody()
    {
        var memory = new ProjectMemory
        {
            Id = "memory01",
            ProjectId = "project1",
            Categories = ["line\nbreak", "review"],
            Description = "A: description\nwith lines",
            CreatedAt = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Markdown = "# Header\n\nBody with a colon: and fences\n---\n"
        };

        var parsed = ProjectMemoryMarkdown.Parse(ProjectMemoryMarkdown.Format(memory), memory.ProjectId, memory.Id);

        Assert.Multiple(() =>
        {
            Assert.That(parsed.Categories, Is.EqualTo(memory.Categories));
            Assert.That(parsed.Description, Is.EqualTo(memory.Description));
            Assert.That(parsed.CreatedAt, Is.EqualTo(memory.CreatedAt));
            Assert.That(parsed.Markdown, Is.EqualTo(memory.Markdown));
        });
    }

    private static ProjectMemoryRegistry Registry(MemoryRepository repository, params string[] projectIds) =>
        new(ProjectRepository(projectIds).Object, repository, TimeProvider.System);

    private static Mock<IProjectRepository> ProjectRepository(params string[] ids)
    {
        var projects = new Mock<IProjectRepository>();
        projects.Setup(value => value.FindByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, CancellationToken _) => ids.Contains(id, StringComparer.Ordinal)
                ? new Project
                {
                    Id = id
                }
                : null);

        return projects;
    }

    private sealed class MemoryRepository : IProjectMemoryRepository
    {
        public ConcurrentDictionary<string, ProjectMemory> Items { get; } = new(StringComparer.Ordinal);

        public Task<List<ProjectMemory>> ListAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.Values.Where(memory => memory.ProjectId == projectId).ToList());

        public Task<ProjectMemory?> FindAsync(string projectId, string memoryId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.TryGetValue($"{projectId}/{memoryId}", out var memory) ? memory : null);

        public Task<bool> TryCreateAsync(ProjectMemory memory, CancellationToken cancellationToken) =>
            Task.FromResult(Items.TryAdd($"{memory.ProjectId}/{memory.Id}", memory));
    }

    private sealed class FailingRepository : IProjectMemoryRepository
    {
        public Task<List<ProjectMemory>> ListAsync(string projectId, CancellationToken cancellationToken) => Task.FromResult(new List<ProjectMemory>());
        public Task<ProjectMemory?> FindAsync(string projectId, string memoryId, CancellationToken cancellationToken) => Task.FromResult<ProjectMemory?>(null);
        public Task<bool> TryCreateAsync(ProjectMemory memory, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new IOException("Blob Storage is unavailable."));
    }
}
