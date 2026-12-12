using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Services.Authentication;
using Shared.Authentication;

namespace API.Functions;

public sealed partial class DeviceLogin(DeviceLoginService service)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<string, AttemptWindow> ApprovalAttempts = new();
    private static int cleanupCounter;

    private static async Task<HttpResponseData> RespondAsync<T>(HttpRequestData request, HttpStatusCode status, T value, CancellationToken cancellationToken)
    {
        var response = request.CreateResponse(status);
        response.Headers.Add("Content-Type", "application/json; charset=utf-8");
        response.Headers.Add("Cache-Control", "no-store");
        await JsonSerializer.SerializeAsync(response.Body, value, JsonOptions, cancellationToken);

        return response;
    }

    // A per-instance backstop; deployments must also enforce a distributed rate limit at the edge.
    private static bool AllowApprovalAttempt(string address)
    {
        var now = DateTimeOffset.UtcNow;

        if (Interlocked.Increment(ref cleanupCounter) % 256 == 0)
        {
            foreach (var entry in ApprovalAttempts)
            {
                if (entry.Value.ExpiresAt < now)
                {
                    ApprovalAttempts.TryRemove(entry.Key, out _);
                }
            }
        }

        var window = ApprovalAttempts.GetOrAdd(address, _ => new AttemptWindow(now));
        lock (window)
        {
            if (window.ExpiresAt <= now)
            {
                window.ExpiresAt = now.AddMinutes(1);
                window.Count = 0;
            }

            return ++window.Count <= 10;
        }
    }

    private sealed class AttemptWindow(DateTimeOffset now)
    {
        public DateTimeOffset ExpiresAt { get; set; } = now.AddMinutes(1);
        public int Count
        {
            get; set;
        }
    }
}
