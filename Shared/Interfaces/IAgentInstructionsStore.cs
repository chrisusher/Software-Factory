namespace Shared.Interfaces;

public interface IAgentInstructionsStore
{
    Task WriteAsync(string path, string instructions, CancellationToken cancellationToken);
    Task<string> ReadAsync(string path, CancellationToken cancellationToken);
    Task DeleteAsync(string path, CancellationToken cancellationToken);
}
