namespace Shared.Projects;

public sealed class ProjectMemory
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string[] Categories { get; set; } = [];
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedAt
    {
        get; set;
    }
    public string Markdown { get; set; } = string.Empty;
}
