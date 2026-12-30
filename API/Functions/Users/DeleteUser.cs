using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Users;

namespace API.Functions.Users;

public sealed class DeleteUser(AccountUserRegistry registry)
{
    [Function("DeleteUser")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Function, "delete", Route = "users/{id}")] HttpRequestData request, string id, CancellationToken token) =>
        await registry.TryDeleteAsync(id, token) ? HttpResponses.Empty(request, HttpStatusCode.NoContent) : HttpResponses.Empty(request, HttpStatusCode.NotFound);
}
