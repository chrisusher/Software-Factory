using System.Net;
using System.Text.Json;
using CLI;
using NUnit.Framework;

namespace Tests;

public class AzureDevOpsPullRequestPublisherTests
{
    [Test]
    public async Task PublishesValidatedPatchAsDraftAndLinksWorkItem()
    {
        using var fixture = new GitFixture();
        var handler = new AdoHandler(fixture.BareRepository);
        using var publisher = new AzureDevOpsPullRequestPublisher("org", "project", "repo", "pat", handler);

        var result = await publisher.PublishAsync(42, "main", fixture.BaseCommit, fixture.Patch, default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Branch, Is.EqualTo("ai-factory/work-item-42"));
            Assert.That(result.Reused, Is.False);
            Assert.That(handler.CreatedDraft, Is.True);
            Assert.That(handler.WorkItemLinked, Is.True);
            Assert.That(handler.WorkItemRelation, Does.Contain("vstfs:///Git/PullRequestId/project-id%2Frepository-id%2F73"));
            Assert.That(handler.PullRequestCreates, Is.EqualTo(1));
            Assert.That(result.Url, Is.EqualTo("https://dev.azure.com/org/project/_git/repo/pullrequest/73"));
        });
        Assert.That(fixture.ReadRemoteFileAsync("ai-factory/work-item-42", "change.txt"), Is.EqualTo("published\n"));
    }

    [Test]
    public async Task EmptyPatchDoesNotContactAzureDevOpsOrPublish()
    {
        using var handler = new AdoHandler("unused");
        using var publisher = new AzureDevOpsPullRequestPublisher("org", "project", "repo", "pat", handler);

        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await publisher.PublishAsync(42, "main", new string('a', 40), "  \n", default));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain("empty patch"));
            Assert.That(handler.PullRequestCreates, Is.Zero);
        });
    }

    [Test]
    public async Task RejectsPatchWhenTargetRefMovedSinceSandboxClone()
    {
        using var fixture = new GitFixture();
        fixture.CommitSourceChange("moved.txt", "moved\n");
        var handler = new AdoHandler(fixture.BareRepository);
        using var publisher = new AzureDevOpsPullRequestPublisher("org", "project", "repo", "pat", handler);

        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await publisher.PublishAsync(42, "main", fixture.BaseCommit, fixture.Patch, default));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain("Patch source mismatch"));
            Assert.That(handler.PullRequestCreates, Is.Zero);
        });
    }

    [Test]
    public async Task ReportsPatchValidationFailureWithoutCreatingPullRequest()
    {
        using var fixture = new GitFixture();
        var handler = new AdoHandler(fixture.BareRepository);
        using var publisher = new AzureDevOpsPullRequestPublisher("org", "project", "repo", "pat", handler);

        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await publisher.PublishAsync(42, "main", fixture.BaseCommit, "not a git patch", default));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain("Git publication command failed"));
            Assert.That(handler.PullRequestCreates, Is.Zero);
        });
    }

    [Test]
    public async Task ReusesPullRequestAfterRetryWhenCreationSucceeded()
    {
        using var fixture = new GitFixture();
        var handler = new AdoHandler(fixture.BareRepository);
        using var publisher = new AzureDevOpsPullRequestPublisher("org", "project", "repo", "pat", handler);
        await publisher.PublishAsync(42, "main", fixture.BaseCommit, fixture.Patch, default);

        var retried = await publisher.PublishAsync(42, "main", "invalid on retry", string.Empty, default);

        Assert.Multiple(() =>
        {
            Assert.That(retried.Reused, Is.True);
            Assert.That(retried.PullRequestId, Is.EqualTo(73));
            Assert.That(handler.PullRequestCreates, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task PreservesPushedBranchAndRecoversWhenPullRequestCreationFails()
    {
        using var fixture = new GitFixture();
        var handler = new AdoHandler(fixture.BareRepository)
        {
            FailFirstPullRequestCreate = true
        };
        using var publisher = new AzureDevOpsPullRequestPublisher("org", "project", "repo", "pat", handler);

        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await publisher.PublishAsync(42, "main", fixture.BaseCommit, fixture.Patch, default));

        Assert.That(error!.Message, Does.Contain("branch was preserved").And.Contain("ai-factory/work-item-42"));
        var recovered = await publisher.PublishAsync(42, "main", fixture.BaseCommit, fixture.Patch, default);

        Assert.Multiple(() =>
        {
            Assert.That(recovered.PullRequestId, Is.EqualTo(73));
            Assert.That(recovered.Reused, Is.False);
            Assert.That(handler.PullRequestCreates, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task RetriesWorkItemWritebackForAnAlreadyCreatedPullRequest()
    {
        using var fixture = new GitFixture();
        var handler = new AdoHandler(fixture.BareRepository)
        {
            FailWorkItemLinkOnce = true
        };
        using var publisher = new AzureDevOpsPullRequestPublisher("org", "project", "repo", "pat", handler);

        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await publisher.PublishAsync(42, "main", fixture.BaseCommit, fixture.Patch, default));
        var retried = await publisher.PublishAsync(42, "main", fixture.BaseCommit, fixture.Patch, default);

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain("work-item link could not be confirmed"));
            Assert.That(retried.Reused, Is.True);
            Assert.That(handler.PullRequestCreates, Is.EqualTo(1));
            Assert.That(handler.WorkItemLinked, Is.True);
        });
    }

    private sealed class AdoHandler(string repositoryPath) : HttpMessageHandler
    {
        public int Requests
        {
            get; private set;
        }
        public int PullRequestCreates
        {
            get; private set;
        }
        public bool CreatedDraft
        {
            get; private set;
        }
        public bool WorkItemLinked
        {
            get; private set;
        }
        public string? WorkItemRelation
        {
            get; private set;
        }
        public bool FailFirstPullRequestCreate
        {
            get; set;
        }
        public bool FailWorkItemLinkOnce
        {
            get; set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var path = request.RequestUri!.PathAndQuery;

            if (request.Method == HttpMethod.Get && path.Contains("/repositories/repo?", StringComparison.Ordinal))
            {
                return Json(new
                {
                    id = "repository-id",
                    remoteUrl = repositoryPath,
                    project = new
                    {
                        id = "project-id"
                    }
                });
            }

            if (request.Method == HttpMethod.Get && path.Contains("/pullrequests?", StringComparison.Ordinal))
            {
                return Json(new
                {
                    value = PullRequestCreates > 0 && !(FailFirstPullRequestCreate && PullRequestCreates == 1)
                        ? new[]
                        {
                            new
                            {
                                pullRequestId = 73
                            }
                        }
                        : Array.Empty<object>()
                });
            }

            if (request.Method == HttpMethod.Post && path.Contains("/pullrequests?", StringComparison.Ordinal))
            {
                PullRequestCreates++;
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                CreatedDraft = body.RootElement.GetProperty("isDraft").GetBoolean();

                if (FailFirstPullRequestCreate && PullRequestCreates == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }

                return Json(new
                {
                    pullRequestId = 73
                });
            }

            if (request.Method == HttpMethod.Get && path.Contains("/workitems/42?", StringComparison.Ordinal))
            {
                return Json(new
                {
                    rev = 8,
                    relations = Array.Empty<object>()
                });
            }

            if (request.Method == HttpMethod.Patch && path.Contains("/workitems/42?", StringComparison.Ordinal))
            {
                if (FailWorkItemLinkOnce)
                {
                    FailWorkItemLinkOnce = false;

                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }
                using var patch = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                WorkItemRelation = patch.RootElement[1].GetProperty("value").GetProperty("url").GetString();
                WorkItemLinked = true;

                return Json(new
                {
                    rev = 9
                });
            }

            Assert.Fail($"Unexpected Azure DevOps request: {request.Method} {path}");

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(value)
        };
    }

    private sealed class GitFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "aifactory-publisher-test-" + Guid.NewGuid().ToString("N"));
        private readonly string _source;
        private readonly string _edit;
        public string BareRepository
        {
            get;
        }
        public string BaseCommit
        {
            get;
        }
        public string Patch
        {
            get;
        }

        public GitFixture()
        {
            Directory.CreateDirectory(_root);
            BareRepository = Path.Combine(_root, "remote.git");
            _source = Path.Combine(_root, "source");
            _edit = Path.Combine(_root, "edit");
            Git(_root, ["init", "--bare", BareRepository]);
            Git(_root, ["init", "-b", "main", _source]);
            Git(_source, ["config", "user.name", "Test"]);
            Git(_source, ["config", "user.email", "test@example.com"]);
            File.WriteAllText(Path.Combine(_source, "change.txt"), "before\n");
            Git(_source, ["add", "."]);
            Git(_source, ["commit", "-m", "base"]);
            Git(_source, ["remote", "add", "origin", BareRepository]);
            Git(_source, ["push", "origin", "main"]);
            BaseCommit = Git(_source, ["rev-parse", "HEAD"]).Trim();
            Git(_root, ["clone", "--branch", "main", BareRepository, _edit]);
            Git(_edit, ["config", "user.name", "Test"]);
            Git(_edit, ["config", "user.email", "test@example.com"]);
            File.WriteAllText(Path.Combine(_edit, "change.txt"), "published\n");
            Patch = Git(_edit, ["diff", "--binary", "HEAD"]);
        }

        public void CommitSourceChange(string file, string content)
        {
            File.WriteAllText(Path.Combine(_source, file), content);
            Git(_source, ["add", "."]);
            Git(_source, ["commit", "-m", "move base"]);
            Git(_source, ["push", "origin", "main"]);
        }

        public string ReadRemoteFileAsync(string branch, string file)
        {
            var checkout = Path.Combine(_root, "readback");
            Git(_root, ["clone", "--branch", branch, BareRepository, checkout]);

            return File.ReadAllText(Path.Combine(checkout, file));
        }

        private static string Git(string directory, string[] arguments)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git")
            {
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = System.Diagnostics.Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(error);
            }

            return output;
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
