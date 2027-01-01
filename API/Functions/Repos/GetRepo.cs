using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Repos;

namespace API.Functions.Repos;

public sealed class GetRepo(RepoRegistry registry)
{
    [Function("GetRepo")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects/{projectId}/repos/{id}")] HttpRequestData request,
        string projectId,
        string id,
        CancellationToken cancellationToken)
    {
        var repo = await registry.FindAsync(projectId, id, cancellationToken);

        return repo is null
            ? HttpResponses.Empty(request, HttpStatusCode.NotFound)
            : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, repo, cancellationToken);
    }
}
