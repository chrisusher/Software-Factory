using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Shared.WorkItems;

namespace CLI;

internal sealed record AgentHandoffContext(InvestigationWorkItem Original, string[] Visited);

internal static class AgentHandoffTicket
{
    private const string Marker = "AI_FACTORY_HANDOFF_STATE:";

    internal static string Format(AgentHandoff handoff)
    {
        return $"AI Factory handoff to {handoff.Target}\n\nInstructions:\n{handoff.Instructions}\n\nOut of scope:\n{handoff.OutOfScope}\n\nAgent path: {string.Join(" -> ", handoff.Visited)}";
    }

    internal static AgentHandoff? Parse(string? text, InvestigationWorkItem? original = null)
    {
        if (text is null)
        {
            return null;
        }
        var decodedText = System.Net.WebUtility.HtmlDecode(Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase));
        var match = Regex.Matches(decodedText, Marker + "([A-Za-z0-9+/=]+)").Cast<Match>().LastOrDefault();

        if (match is not null)
        {
            try
            {
                var bytes = Convert.FromBase64String(match.Groups[1].Value);

                return JsonSerializer.Deserialize<AgentHandoff>(bytes) ?? throw new JsonException();
            }
            catch (Exception ex) when (ex is FormatException or JsonException)
            {
                throw new InvalidOperationException("The work item's handoff state is malformed.", ex);
            }
        }

        const string targetPrefix = "AI Factory handoff to ";
        const string instructionsDelimiter = "\n\nInstructions:\n";
        const string outOfScopeDelimiter = "\n\nOut of scope:\n";
        const string agentPathDelimiter = "\n\nAgent path: ";
        var instructionsIndex = decodedText.IndexOf(instructionsDelimiter, StringComparison.Ordinal);
        var outOfScopeIndex = decodedText.LastIndexOf(outOfScopeDelimiter, StringComparison.Ordinal);
        var agentPathIndex = decodedText.LastIndexOf(agentPathDelimiter, StringComparison.Ordinal);

        if (!decodedText.StartsWith(targetPrefix, StringComparison.Ordinal) || instructionsIndex < targetPrefix.Length ||
            outOfScopeIndex <= instructionsIndex || agentPathIndex <= outOfScopeIndex)
        {
            return null;
        }

        var target = decodedText[targetPrefix.Length..instructionsIndex].Trim();
        var instructions = decodedText[(instructionsIndex + instructionsDelimiter.Length)..outOfScopeIndex].Trim();
        var outOfScope = decodedText[(outOfScopeIndex + outOfScopeDelimiter.Length)..agentPathIndex].Trim();
        var visited = decodedText[(agentPathIndex + agentPathDelimiter.Length)..].Trim()
            .Split(" -> ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(instructions) || string.IsNullOrWhiteSpace(outOfScope) ||
            visited.Length == 0 || visited[^1] != target || visited.Distinct(StringComparer.Ordinal).Count() != visited.Length)
        {
            return null;
        }

        return new AgentHandoff(target, instructions, outOfScope, original ?? new InvestigationWorkItem(null, null), visited);
    }
}
