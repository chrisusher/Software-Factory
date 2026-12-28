namespace Shared.WorkItems;

public sealed record AgentHandoff(string Target, string Instructions, string OutOfScope, InvestigationWorkItem Original, string[] Visited);
