using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Repos;

namespace API.Functions.Repos;

public sealed class DeleteRepo(RepoRegistry registry)
{
    [Function("DeleteRepo")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "projects/{projectId}/repos/{id}")] HttpRequestData request,
        string projectId,
        string id,
        CancellationToken cancellationToken) =>
        await registry.TryDeleteAsync(projectId, id, cancellationToken)
            ? HttpResponses.Empty(request, HttpStatusCode.NoContent)
            : HttpResponses.Empty(request, HttpStatusCode.NotFound);
}
