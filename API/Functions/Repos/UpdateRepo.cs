using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Repos;
using Shared.Repos;

namespace API.Functions.Repos;

public sealed class UpdateRepo(RepoRegistry registry)
{
    [Function("UpdateRepo")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "projects/{projectId}/repos/{id}")] HttpRequestData request,
        string projectId,
        string id,
        CancellationToken cancellationToken)
    {
        Repo? repo;

        try
        {
            repo = await JsonSerializer.DeserializeAsync<Repo>(request.Body, HttpResponses.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid repo JSON."
            }, cancellationToken);
        }

        var updated = await registry.TryUpdateAsync(projectId, id, repo, cancellationToken);

        return updated switch
        {
            true => await HttpResponses.JsonAsync(request, HttpStatusCode.OK, repo!, cancellationToken),
            false => HttpResponses.Empty(request, HttpStatusCode.NotFound),
            null => await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest,
                new
                {
                    error = "Repo ID and project ownership must match the route and provider must be ADO or GitHub."
                }, cancellationToken)
        };
    }
}
