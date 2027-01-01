using System.Text.Json;

namespace Shared.Agents;

public static class AgentDefinitionMarkdown
{
    private static readonly string[] RequiredFields = ["id", "name", "description", "workspaceAccessMode", "allowedHandoffTargets"];

    public static AgentDefinition Parse(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        if (lines.Length < 3 || lines[0] != "---")
        {
            throw new FormatException("Agent Markdown must start with a YAML front matter block.");
        }

        var end = Array.IndexOf(lines, "---", 1);

        if (end < 0)
        {
            throw new FormatException("Agent Markdown has no closing front matter delimiter.");
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in lines[1..end])
        {
            var separator = line.IndexOf(':');

            if (separator < 1 || !fields.TryAdd(line[..separator].Trim(), line[(separator + 1)..].Trim()))
            {
                throw new FormatException($"Invalid or repeated agent front matter field: '{line}'.");
            }
        }

        var missing = RequiredFields.Where(field => !fields.ContainsKey(field)).ToArray();

        if (missing.Length > 0)
        {
            throw new FormatException($"Agent Markdown is missing front matter fields: {string.Join(", ", missing)}.");
        }

        var instructions = string.Join('\n', lines[(end + 1)..]);

        if (instructions.StartsWith('\n'))
        {
            instructions = instructions[1..];
        }

        return new AgentDefinition
        {
            Id = fields["id"],
            Name = fields["name"],
            Description = fields["description"],
            WorkspaceAccessMode = fields["workspaceAccessMode"],
            AllowedHandoffTargets = JsonSerializer.Deserialize<string[]>(fields["allowedHandoffTargets"])
                ?? throw new FormatException("allowedHandoffTargets must be a JSON array."),
            Instructions = instructions
        };
    }

    public static string Format(AgentDefinition definition) => $"---\n" +
        $"id: {definition.Id}\n" +
        $"name: {(definition.Name.Trim().Length == 0 ? definition.Id : definition.Name)}\n" +
        $"description: {definition.Description}\n" +
        $"workspaceAccessMode: {definition.WorkspaceAccessMode}\n" +
        $"allowedHandoffTargets: {JsonSerializer.Serialize(definition.AllowedHandoffTargets)}\n" +
        $"---\n\n{definition.Instructions.TrimEnd('\n')}\n";
}
