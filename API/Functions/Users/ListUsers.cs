using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Users;

namespace API.Functions.Users;

public sealed class ListUsers(AccountUserRegistry registry)
{
    [Function("ListUsers")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Function, "get", Route = "users")] HttpRequestData request, CancellationToken token) =>
        await HttpResponses.JsonAsync(request, HttpStatusCode.OK, await registry.ListAsync(token), token);
}
