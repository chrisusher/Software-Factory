using Shared.Identifiers;
using Shared.Interfaces;
using Shared.Projects;

namespace Services.Projects;

public sealed class ProjectMemoryRegistry(IProjectRepository projects, IProjectMemoryRepository memories, TimeProvider timeProvider)
{
    public async Task<List<ProjectMemory>?> ListAsync(string projectId, CancellationToken cancellationToken)
    {
        if (await projects.FindByIdAsync(projectId, cancellationToken) is null)
        {
            return null;
        }

        return await memories.ListAsync(projectId, cancellationToken);
    }

    public async Task<ProjectMemory?> FindAsync(string projectId, string memoryId, CancellationToken cancellationToken)
    {
        if (await projects.FindByIdAsync(projectId, cancellationToken) is null)
        {
            return null;
        }

        return await memories.FindAsync(projectId, memoryId, cancellationToken);
    }

    public async Task<ProjectMemoryCreationResult> TryCreateAsync(
        string projectId,
        string[]? categories,
        string? description,
        string? markdown,
        CancellationToken cancellationToken)
    {
        if (categories is null || categories.Length == 0 || categories.Any(string.IsNullOrWhiteSpace) ||
            categories.Distinct(StringComparer.Ordinal).Count() != categories.Length ||
            string.IsNullOrWhiteSpace(description) || string.IsNullOrWhiteSpace(markdown))
        {
            return ProjectMemoryCreationResult.Invalid;
        }

        if (await projects.FindByIdAsync(projectId, cancellationToken) is null)
        {
            return ProjectMemoryCreationResult.ProjectMissing;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var memory = new ProjectMemory
            {
                Id = EntityIds.Create(),
                ProjectId = projectId,
                Categories = categories,
                Description = description,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime,
                Markdown = markdown
            };

            if (await memories.TryCreateAsync(memory, cancellationToken))
            {
                return ProjectMemoryCreationResult.Created(memory);
            }
        }

        return ProjectMemoryCreationResult.StorageConflict;
    }
}

public sealed record ProjectMemoryCreationResult(ProjectMemoryCreationStatus Status, ProjectMemory? Memory = null)
{
    public static ProjectMemoryCreationResult Invalid { get; } = new(ProjectMemoryCreationStatus.Invalid);
    public static ProjectMemoryCreationResult ProjectMissing { get; } = new(ProjectMemoryCreationStatus.ProjectMissing);
    public static ProjectMemoryCreationResult StorageConflict { get; } = new(ProjectMemoryCreationStatus.StorageConflict);
    public static ProjectMemoryCreationResult Created(ProjectMemory memory) => new(ProjectMemoryCreationStatus.Created, memory);
}

public enum ProjectMemoryCreationStatus
{
    Created,
    Invalid,
    ProjectMissing,
    StorageConflict
}
