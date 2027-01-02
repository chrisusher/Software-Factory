using System.Text.Json;

namespace Shared.Projects;

public static class ProjectMemoryMarkdown
{
    public static string Format(ProjectMemory memory) =>
        $"---\n" +
        $"categories: {JsonSerializer.Serialize(memory.Categories)}\n" +
        $"description: {JsonSerializer.Serialize(memory.Description)}\n" +
        $"createdAt: {JsonSerializer.Serialize(memory.CreatedAt)}\n" +
        $"---\n{memory.Markdown}";

    public static ProjectMemory Parse(string markdown, string projectId, string id)
    {
        var frontMatterEnd = markdown.IndexOf("\n---\n", 4, StringComparison.Ordinal);

        if (!markdown.StartsWith("---\n", StringComparison.Ordinal) || frontMatterEnd < 0)
        {
            throw new FormatException("Project memory Markdown has invalid front matter.");
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in markdown[4..frontMatterEnd].Split('\n'))
        {
            var separator = line.IndexOf(':');

            if (separator < 1 || !fields.TryAdd(line[..separator], line[(separator + 1)..].TrimStart()))
            {
                throw new FormatException("Project memory Markdown has invalid front matter.");
            }
        }

        if (!fields.TryGetValue("categories", out var categories) ||
            !fields.TryGetValue("description", out var description) ||
            !fields.TryGetValue("createdAt", out var createdAt))
        {
            throw new FormatException("Project memory Markdown is missing metadata.");
        }

        return new ProjectMemory
        {
            Id = id,
            ProjectId = projectId,
            Categories = JsonSerializer.Deserialize<string[]>(categories) ?? [],
            Description = JsonSerializer.Deserialize<string>(description) ?? string.Empty,
            CreatedAt = JsonSerializer.Deserialize<DateTime>(createdAt),
            Markdown = markdown[(frontMatterEnd + "\n---\n".Length)..]
        };
    }
}
