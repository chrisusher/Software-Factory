using Shared.Enums;

namespace Shared.Projects;

public sealed record ProjectMemoryCreationResult(ProjectMemoryCreationStatus Status, ProjectMemory? Memory = null)
{
    public static ProjectMemoryCreationResult Invalid { get; } = new(ProjectMemoryCreationStatus.Invalid);
    public static ProjectMemoryCreationResult ProjectMissing { get; } = new(ProjectMemoryCreationStatus.ProjectMissing);
    public static ProjectMemoryCreationResult StorageConflict { get; } = new(ProjectMemoryCreationStatus.StorageConflict);
    public static ProjectMemoryCreationResult Created(ProjectMemory memory) => new(ProjectMemoryCreationStatus.Created, memory);
}
