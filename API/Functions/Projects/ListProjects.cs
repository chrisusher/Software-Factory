using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Projects;

namespace API.Functions.Projects;

public sealed class ListProjects(ProjectRegistry registry)
{
    [Function("ListProjects")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "projects")] HttpRequestData request,
        CancellationToken cancellationToken) =>
        await HttpResponses.JsonAsync(request, HttpStatusCode.OK, await registry.ListAsync(cancellationToken), cancellationToken);
}
