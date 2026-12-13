using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Services.WorkItems;

namespace API.Functions.WorkItems;

public sealed class WorkItemUpdated(AzureDevOpsWorkItemProvider service, IConfiguration configuration, ILogger<WorkItemUpdated> logger)
{
    [Function("WorkItemUpdated")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "ado/work-item-updated")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var username = configuration["AdoWebhook:Username"];
        var password = configuration["AdoWebhook:Password"];

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogError("Azure DevOps webhook credentials are not configured.");

            return request.CreateResponse(HttpStatusCode.ServiceUnavailable);
        }

        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(username + ":" + password));
        var supplied = request.Headers.TryGetValues("Authorization", out var values) ? values.SingleOrDefault() : null;

        if (supplied is null || !CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)), SHA256.HashData(Encoding.UTF8.GetBytes(supplied))))
        {
            return request.CreateResponse(HttpStatusCode.Unauthorized);
        }

        try
        {
            using var payload = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
            await service.HandleAsync(payload.RootElement, cancellationToken);

            return request.CreateResponse(HttpStatusCode.Accepted);
        }
        catch (JsonException)
        {
            return request.CreateResponse(HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Work item event processing failed. If a claim was created, it will not be retried automatically.");

            return request.CreateResponse(HttpStatusCode.InternalServerError);
        }
    }
}
