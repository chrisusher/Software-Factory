using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace CLI;

internal sealed class AzureDevOpsPullRequestPublisher : IDisposable
{
    private readonly HttpClient _client;
    private readonly string _projectPath;
    private readonly string _repository;
    private readonly string _organization;
    private readonly string _pat;

    public AzureDevOpsPullRequestPublisher(string organization, string project, string repository, string pat, HttpMessageHandler? handler = null)
    {
        _organization = organization;
        _repository = repository;
        _pat = pat;
        _projectPath = Uri.EscapeDataString(project);
        _client = handler is null ? new HttpClient() : new HttpClient(handler);
        _client.BaseAddress = new Uri($"https://dev.azure.com/{Uri.EscapeDataString(organization)}/{_projectPath}/");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($":{pat}")));
    }

    public async Task<PublicationResult> PublishAsync(int workItemId, string targetBranch, string baseCommit, string patch, CancellationToken cancellationToken)
    {
        var repository = await GetRepositoryAsync(cancellationToken);
        var sourceBranch = $"ai-factory/work-item-{workItemId}";
        var sourceRef = "refs/heads/" + sourceBranch;
        var targetRef = "refs/heads/" + targetBranch;
        var existing = await FindPullRequestAsync(repository.Id, sourceRef, targetRef, cancellationToken);

        if (existing is not null)
        {
            try
            {
                await LinkWorkItemAsync(workItemId, repository.ProjectId, repository.Id, existing.Id, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or OperationCanceledException or JsonException)
            {
                throw new InvalidOperationException($"Draft pull request {existing.Url} exists, but its work-item link could not be confirmed. Retry to finish the association. {ex.Message}", ex);
            }

            return new(existing.Id, existing.Url, sourceBranch, true);
        }

        if (string.IsNullOrWhiteSpace(patch))
        {
            throw new InvalidOperationException("The agent returned an empty patch; no pull request was published.");
        }

        if (baseCommit.Length is not (40 or 64) || !baseCommit.All(Uri.IsHexDigit))
        {
            throw new InvalidOperationException("The patch source commit is invalid; no pull request was published.");
        }

        var directory = Path.Combine(Path.GetTempPath(), "aifactory-publish-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var patchPath = Path.Combine(directory, "agent.patch");
        await File.WriteAllTextAsync(patchPath, patch, cancellationToken);
        var pushed = false;

        try
        {
            var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($":{_pat}"));
            await RunGitAsync(directory, ["-c", "http.extraheader=AUTHORIZATION: basic " + auth, "clone", "--branch", targetBranch, "--", repository.RemoteUrl, Path.Combine(directory, "repo")], cancellationToken);
            var worktree = Path.Combine(directory, "repo");
            var currentCommit = (await RunGitAsync(worktree, ["rev-parse", "HEAD"], cancellationToken)).Trim();

            if (!currentCommit.Equals(baseCommit, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Patch source mismatch: expected {baseCommit}, but target ref is {currentCommit}. No changes were published.");
            }

            await RunGitAsync(worktree, ["apply", "--check", patchPath], cancellationToken);
            await RunGitAsync(worktree, ["apply", patchPath], cancellationToken);
            var status = await RunGitAsync(worktree, ["status", "--porcelain"], cancellationToken);

            if (string.IsNullOrWhiteSpace(status))
            {
                throw new InvalidOperationException("The patch contains no changes; no pull request was published.");
            }

            await RunGitAsync(worktree, ["switch", "-c", sourceBranch], cancellationToken);
            await RunGitAsync(worktree, ["add", "--all"], cancellationToken);
            await RunGitAsync(worktree, ["-c", "core.hooksPath=/dev/null", "-c", "user.name=AI Factory", "-c", "user.email=ai-factory@localhost", "commit", "-m", $"AI Factory work item {workItemId}"], cancellationToken);

            try
            {
                await RunGitAsync(worktree, ["-c", "http.extraheader=AUTHORIZATION: basic " + auth, "push", "origin", "HEAD:" + sourceRef], cancellationToken);
                pushed = true;
            }
            catch (InvalidOperationException pushError)
            {
                // A retry after a successful push but failed PR creation can reuse the preserved branch.
                var remote = await RunGitAsync(worktree, ["-c", "http.extraheader=AUTHORIZATION: basic " + auth, "ls-remote", "origin", sourceRef], cancellationToken);

                if (string.IsNullOrWhiteSpace(remote))
                {
                    throw new InvalidOperationException($"Could not push the work-item branch {sourceBranch}: {pushError.Message}", pushError);
                }
                await RunGitAsync(worktree, ["-c", "http.extraheader=AUTHORIZATION: basic " + auth, "fetch", "origin", sourceRef], cancellationToken);
                var existingSubject = (await RunGitAsync(worktree, ["show", "-s", "--format=%s", "FETCH_HEAD"], cancellationToken)).Trim();
                var existingTree = (await RunGitAsync(worktree, ["rev-parse", "FETCH_HEAD^{tree}"], cancellationToken)).Trim();
                var expectedTree = (await RunGitAsync(worktree, ["rev-parse", "HEAD^{tree}"], cancellationToken)).Trim();
                var existingParent = (await RunGitAsync(worktree, ["rev-parse", "FETCH_HEAD^"], cancellationToken)).Trim();

                if (!existingSubject.Equals($"AI Factory work item {workItemId}", StringComparison.Ordinal) ||
                    !existingTree.Equals(expectedTree, StringComparison.Ordinal) ||
                    !existingParent.Equals(baseCommit, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"The branch {sourceBranch} already exists and does not match this validated work-item patch; it was left unchanged.", pushError);
                }
                pushed = true;
            }

            var pullRequest = await CreatePullRequestAsync(repository.Id, sourceRef, targetRef, workItemId, cancellationToken);

            try
            {
                await LinkWorkItemAsync(workItemId, repository.ProjectId, repository.Id, pullRequest.Id, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or OperationCanceledException or JsonException)
            {
                throw new InvalidOperationException($"Draft pull request {pullRequest.Url} was created, but its work-item link could not be confirmed. Retry to finish the association. {ex.Message}", ex);
            }

            return new(pullRequest.Id, pullRequest.Url, sourceBranch, false);
        }
        catch (Exception ex) when (pushed && ex is HttpRequestException or InvalidOperationException or OperationCanceledException or JsonException)
        {
            throw new InvalidOperationException($"Publication failed after pushing {sourceBranch}; the branch was preserved for retry or recovery. {ex.Message}", ex);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private async Task<RepositoryInfo> GetRepositoryAsync(CancellationToken cancellationToken)
    {
        using var response = await _client.GetAsync($"_apis/git/repositories/{Uri.EscapeDataString(_repository)}?api-version=7.1", cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root = document.RootElement;

        return new(root.GetProperty("id").GetString()!, root.GetProperty("remoteUrl").GetString()!, root.GetProperty("project").GetProperty("id").GetString()!);
    }

    private async Task<PullRequestInfo?> FindPullRequestAsync(string repositoryId, string sourceRef, string targetRef, CancellationToken cancellationToken)
    {
        var path = $"_apis/git/repositories/{repositoryId}/pullrequests?searchCriteria.status=active&searchCriteria.sourceRefName={Uri.EscapeDataString(sourceRef)}&searchCriteria.targetRefName={Uri.EscapeDataString(targetRef)}&api-version=7.1";
        using var response = await _client.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var value = document.RootElement.GetProperty("value");

        return value.GetArrayLength() == 0 ? null : ParsePullRequest(value[0]);
    }

    private async Task<PullRequestInfo> CreatePullRequestAsync(string repositoryId, string sourceRef, string targetRef, int workItemId, CancellationToken cancellationToken)
    {
        using var response = await _client.PostAsJsonAsync($"_apis/git/repositories/{repositoryId}/pullrequests?api-version=7.1", new
        {
            sourceRefName = sourceRef,
            targetRefName = targetRef,
            title = $"AI Factory: work item {workItemId}",
            description = $"Automated implementation for Azure DevOps work item {workItemId}.",
            isDraft = true
        }, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        return ParsePullRequest(document.RootElement);
    }

    private async Task LinkWorkItemAsync(int workItemId, string projectId, string repositoryId, int pullRequestId, CancellationToken cancellationToken)
    {
        var itemPath = $"_apis/wit/workitems/{workItemId}?$expand=relations&api-version=7.1";
        using var get = await _client.GetAsync(itemPath, cancellationToken);
        get.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await get.Content.ReadAsStringAsync(cancellationToken));
        var relationUrl = $"vstfs:///Git/PullRequestId/{projectId}%2F{repositoryId}%2F{pullRequestId}";

        if (document.RootElement.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array &&
            relations.EnumerateArray().Any(x => x.TryGetProperty("url", out var url) && url.GetString() == relationUrl))
        {
            return;
        }

        var revision = document.RootElement.GetProperty("rev").GetInt32();
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"_apis/wit/workitems/{workItemId}?api-version=7.1");
        request.Content = JsonContent.Create(new object[]
        {
            new
            {
                op = "test",
                path = "/rev",
                value = revision
            },
            new
            {
                op = "add",
                path = "/relations/-",
                value = new
                {
                    rel = "ArtifactLink",
                    url = relationUrl,
                    attributes = new
                    {
                        name = "Pull Request"
                    }
                }
            }
        });
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json-patch+json");
        using var response = await _client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private PullRequestInfo ParsePullRequest(JsonElement element)
    {
        var id = element.GetProperty("pullRequestId").GetInt32();
        var links = element.TryGetProperty("_links", out var referenceLinks) &&
            referenceLinks.TryGetProperty("web", out var webLink) && webLink.TryGetProperty("href", out var href)
            ? href.GetString()
            : null;
        var url = string.IsNullOrWhiteSpace(links)
            ? $"https://dev.azure.com/{Uri.EscapeDataString(_organization)}/{_projectPath}/_git/{Uri.EscapeDataString(_repository)}/pullrequest/{id}"
            : links;

        return new(id, url);
    }

    private static async Task<string> RunGitAsync(string workingDirectory, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start git for Azure DevOps PR publication.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }

            throw;
        }

        var stdout = await output;
        var stderr = await error;

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Git publication command failed ({process.ExitCode}): {stderr.Trim()}");
        }

        return stdout;
    }

    public void Dispose() => _client.Dispose();

    private sealed record RepositoryInfo(string Id, string RemoteUrl, string ProjectId);
    private sealed record PullRequestInfo(int Id, string Url);
}

internal sealed record PublicationResult(int PullRequestId, string Url, string Branch, bool Reused);
