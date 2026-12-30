using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Authentication;
using Shared.Authentication;

namespace API.Functions;

public sealed partial class DeviceLogin
{
    [Function("PollDeviceLogin")]
    public async Task<HttpResponseData> Poll(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", "options", Route = "device-login/poll")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        if (request.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
        {
            return request.CreateResponse(HttpStatusCode.NoContent);
        }

        try
        {
            var body = await JsonSerializer.DeserializeAsync<PollDeviceLoginRequest>(request.Body, HttpResponses.JsonOptions, cancellationToken);
            var result = await service.PollAsync(body?.DeviceCode ?? string.Empty, cancellationToken);

            return await HttpResponses.JsonAsync(request, HttpStatusCode.OK, result, cancellationToken);
        }
        catch (JsonException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Invalid request."
            }, cancellationToken);
        }
    }

}
