using System.Net;
using System.Text.Json;
using CLI;
using NUnit.Framework;

namespace Tests;

public class SetupCommandTests
{
    [Test]
    public void PipelineYamlChecksOutConfiguredRefAndRunsVerifiedImplementationCommand()
    {
        var yaml = SetupCommand.PipelineYaml("org name", "project name", "pool", "https://storage.example/builds", "repo name", "main");

        Assert.Multiple(() =>
        {
            Assert.That(yaml, Does.Contain("https://dev.azure.com/org%20name/project%20name/_git/repo%20name"));
            Assert.That(yaml, Does.Contain("implement --organization"));
            Assert.That(yaml, Does.Contain("--source-commit \"$source_commit\""));
            Assert.That(yaml, Does.Contain("ADO_VERIFICATION_COMMAND: $(ADO_VERIFICATION_COMMAND)"));
            Assert.That(yaml, Does.Not.Contain("__REPOSITORY_URL__"));
        });
    }

    [Test]
    public async Task UpdatePipelineYamlAsync_ManagedYamlChanged_CommitsToSelectedBranchAndRepository()
    {
        var handler = new GitHandler("# Managed by AI Factory\nold");
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://dev.azure.com/org/")
        };
        const string yaml = "# Managed by AI Factory\nnew";

        await SetupCommand.UpdatePipelineYamlAsync(client, "project/_apis/git/repositories/repo-id", "feature/test", "refs/heads/feature/test", "old-commit", "/.aifactory/investigate.yml", yaml, CancellationToken.None);

        Assert.That(handler.ReadUri, Does.Contain("repositories/repo-id/items"));
        Assert.That(handler.ReadUri, Does.Contain("versionDescriptor.version=feature%2Ftest"));
        Assert.That(handler.PushUri, Does.Contain("repositories/repo-id/pushes"));
        using var push = JsonDocument.Parse(handler.PushBody!);
        var update = push.RootElement.GetProperty("refUpdates")[0];
        var change = push.RootElement.GetProperty("commits")[0].GetProperty("changes")[0];
        Assert.Multiple(() =>
        {
            Assert.That(update.GetProperty("name").GetString(), Is.EqualTo("refs/heads/feature/test"));
            Assert.That(update.GetProperty("oldObjectId").GetString(), Is.EqualTo("old-commit"));
            Assert.That(change.GetProperty("changeType").GetString(), Is.EqualTo("edit"));
            Assert.That(change.GetProperty("item").GetProperty("path").GetString(), Is.EqualTo("/.aifactory/investigate.yml"));
            Assert.That(change.GetProperty("newContent").GetProperty("content").GetString(), Is.EqualTo(yaml));
        });
    }

    [Test]
    public async Task UpdatePipelineYamlAsync_ManagedYamlUnchanged_DoesNotCreateCommit()
    {
        const string yaml = "# Managed by AI Factory\ncontent";
        var handler = new GitHandler(yaml.Replace("\n", "\r\n"));
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://dev.azure.com/org/")
        };

        await SetupCommand.UpdatePipelineYamlAsync(client, "project/_apis/git/repositories/repo-id", "main", "refs/heads/main", "old-commit", "/.aifactory/investigate.yml", yaml, CancellationToken.None);

        Assert.That(handler.PushBody, Is.Null);
    }

    private sealed class GitHandler(string current) : HttpMessageHandler
    {
        public string? ReadUri
        {
            get; private set;
        }
        public string? PushUri
        {
            get; private set;
        }
        public string? PushBody
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                ReadUri = request.RequestUri!.AbsoluteUri;

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(current)
                };
            }

            PushUri = request.RequestUri!.AbsoluteUri;
            PushBody = await request.Content!.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}")
            };
        }
    }
}
