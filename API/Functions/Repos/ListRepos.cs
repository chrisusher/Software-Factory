using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Repos;

namespace API.Functions.Repos;

public sealed class ListRepos(RepoRegistry registry)
{
    [Function("ListRepos")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects/{projectId}/repos")] HttpRequestData request,
        string projectId,
        CancellationToken cancellationToken) =>
        await HttpResponses.JsonAsync(request, HttpStatusCode.OK,
            await registry.ListAsync(projectId, cancellationToken), cancellationToken);
}
