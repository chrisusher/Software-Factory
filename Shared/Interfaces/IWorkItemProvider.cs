using Shared.Enums;
using Shared.WorkItems;

namespace Shared.Interfaces;

public interface IWorkItemProvider : IDisposable
{
    Task<InvestigationWorkItem> GetAsync(int id, CancellationToken cancellationToken);
    Task<AgentHandoff?> GetHandoffAsync(int id, CancellationToken cancellationToken);
    Task<bool> HasAgentTagAsync(int id, string agent, CancellationToken cancellationToken);
    Task WriteHandoffAsync(int id, AgentHandoff handoff, CancellationToken cancellationToken);
    Task AddCommentAsync(int id, string text, CancellationToken cancellationToken);
    Task SetStatusAsync(int id, InvestigationStatus status, CancellationToken cancellationToken);
}
