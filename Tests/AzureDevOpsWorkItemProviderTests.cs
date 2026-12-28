using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CLI;
using NUnit.Framework;
using Shared.Enums;

namespace Tests;

public class AzureDevOpsWorkItemProviderTests
{
    [TestCase("ai-factory; other; ai-factory-running", "replace", "ai-factory; other; ai-factory-completed")]
    [TestCase(null, "add", "ai-factory-completed")]
    public async Task SetStatusReplacesExistingStatusTags(string? originalTags, string expectedOperation, string expectedTags)
    {
        var handler = new WorkItemHandler(originalTags);
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", handler);

        await provider.SetStatusAsync(42, InvestigationStatus.Completed, CancellationToken.None);

        using var patch = JsonDocument.Parse(handler.PatchBody!);
        Assert.Multiple(() =>
        {
            Assert.That(patch.RootElement[0].GetProperty("value").GetInt32(), Is.EqualTo(7));
            Assert.That(patch.RootElement[1].GetProperty("op").GetString(), Is.EqualTo(expectedOperation));
            Assert.That(patch.RootElement[1].GetProperty("value").GetString(), Is.EqualTo(expectedTags));
        });
    }

    [TestCase("other; ai-factory:implementer", "implementer", true)]
    [TestCase("ai-factory:planner; ai-factory:implementer", "implementer", false)]
    [TestCase("ai-factory:planner", "implementer", false)]
    [TestCase(null, "implementer", false)]
    public async Task HandoffRequiresExactlyOneMatchingAgentTag(string? tags, string agent, bool expected)
    {
        using var provider = new AzureDevOpsWorkItemProvider("org", "project", "pat", new WorkItemHandler(tags));
        Assert.That(await provider.HasAgentTagAsync(42, agent, CancellationToken.None), Is.EqualTo(expected));
    }

    private sealed class WorkItemHandler(string? tags) : HttpMessageHandler
    {
        public string? PatchBody
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                var fields = new Dictionary<string, string?>();

                if (tags is not null)
                {
                    fields["System.Tags"] = tags;
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { rev = 7, fields })
                };
            }

            PatchBody = await request.Content!.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
