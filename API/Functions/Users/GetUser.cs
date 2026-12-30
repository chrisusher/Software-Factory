using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Users;

namespace API.Functions.Users;

public sealed class GetUser(AccountUserRegistry registry)
{
    [Function("GetUser")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Function, "get", Route = "users/{id}")] HttpRequestData request, string id, CancellationToken token)
    {
        var user = await registry.FindAsync(id, token);

        return user is null ? HttpResponses.Empty(request, HttpStatusCode.NotFound) : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, user, token);
    }
}
