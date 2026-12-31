using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Factories;

namespace API.Functions.Factories;

public sealed class ListFactories(FactoryRegistry registry)
{
    [Function("ListFactories")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "factories")] HttpRequestData request,
        CancellationToken cancellationToken) =>
        await HttpResponses.JsonAsync(request, HttpStatusCode.OK, await registry.ListAsync(cancellationToken), cancellationToken);
}
