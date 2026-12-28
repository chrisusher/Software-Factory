using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CLI;

internal sealed record AgentHandoffContext(InvestigationWorkItem Original, string[] Visited);
internal sealed record AgentHandoff(string Target, string Instructions, string OutOfScope, InvestigationWorkItem Original, string[] Visited);

internal static class AgentHandoffTicket
{
    private const string Marker = "AI_FACTORY_HANDOFF_STATE:";

    internal static string Format(AgentHandoff handoff)
    {
        var state = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(handoff)));

        return $"AI Factory handoff to {handoff.Target}\n\nInstructions:\n{handoff.Instructions}\n\nOut of scope:\n{handoff.OutOfScope}\n\n{Marker}{state}";
    }

    internal static AgentHandoff? Parse(string? text)
    {
        if (text is null)
        {
            return null;
        }
        var match = Regex.Matches(System.Net.WebUtility.HtmlDecode(text), Marker + "([A-Za-z0-9+/=]+)").Cast<Match>().LastOrDefault();

        if (match is null)
        {
            return null;
        }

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
}
