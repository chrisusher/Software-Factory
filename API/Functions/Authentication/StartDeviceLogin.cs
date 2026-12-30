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
    [Function("StartDeviceLogin")]
    public async Task<HttpResponseData> Start(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", "options", Route = "device-login/start")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        if (request.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
        {
            return request.CreateResponse(HttpStatusCode.NoContent);
        }

        try
        {
            var body = await JsonSerializer.DeserializeAsync<StartDeviceLoginRequest>(request.Body, HttpResponses.JsonOptions, cancellationToken);
            var result = await service.StartAsync(body?.Email ?? string.Empty, cancellationToken);

            return result is null
                ? await HttpResponses.JsonAsync(request, HttpStatusCode.NotFound, new
                {
                    error = "Account not found."
                }, cancellationToken)
                : await HttpResponses.JsonAsync(request, HttpStatusCode.OK, result, cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return await HttpResponses.JsonAsync(request, HttpStatusCode.BadRequest, new
            {
                error = "Enter a valid email address."
            }, cancellationToken);
        }
    }

}
