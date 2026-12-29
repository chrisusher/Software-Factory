# Implementation sandbox

`aifactory implement` runs a registry-selected sequence of agents in one Docker cloud sandbox and writes a Git patch to the pipeline runner. It is a building block for the implementation pipeline; it does not push a branch, create a pull request, or update the work item. The existing `investigate` command and its pipeline retain their separate handoff behavior.

The caller must check out the configured repository and verify its repository identity, target ref, and full source commit before invoking the command. Pass that commit, the checkout directory, a new patch destination, and a verification command appropriate for the target repository. The CLI checks that the supplied commit exists in that checkout. It copies a shallow Git snapshot of that commit to the sandbox, independent of local uncommitted changes. Repositories with submodules are rejected because their contents cannot be captured from the parent commit alone. Git LFS objects and other externally managed content must be available to the sandbox separately.

For example, after setting `ADO_PAT`, `DOCKER_ID`, `DOCKER_PAT`, `AIFACTORY_API_URL`, and `AIFACTORY_LIST_AGENTS_KEY` on the runner:

```sh
aifactory implement --organization ORG --project PROJECT --work-item-id 123 \
  --source-directory "$CHECKOUT" --source-commit "$VERIFIED_COMMIT" \
  --patch-output "$ARTIFACT_DIR/changes.patch" --agent planner \
  --verification-command 'dotnet restore AI-Factory.slnx && dotnet build AI-Factory.slnx --configuration Release --no-restore --warnaserror && dotnet format whitespace AI-Factory.slnx --no-restore && dotnet format analyzers AI-Factory.slnx --diagnostics AT0001 AT0002 --severity info --no-restore && dotnet format whitespace AI-Factory.slnx --no-restore --verify-no-changes && dotnet format analyzers AI-Factory.slnx --diagnostics AT0001 AT0002 --severity info --no-restore --verify-no-changes && dotnet build AI-Factory.slnx --configuration Release --no-restore --warnaserror && dotnet test AI-Factory.slnx --configuration Release --no-build --no-restore'
```

The verification command executes inside the sandbox after a completed agent result; its nonzero exit prevents patch export. The command must include all checks required by the target repository. Each handoff starts a new Codex session in the same checkout. The runner reads the work item and agent registry once and passes their non-secret contents into the sandbox; the Azure DevOps PAT, registry key, and Docker login credentials are not copied there. Docker cloud's configured Codex credential remains necessary for the sessions.

On completion, the patch contains tracked changes and unignored new files, including binary changes, relative to the supplied source commit. An empty patch is possible. A blocked response, failed verification, cancellation, or failed cleanup produces no patch. The sandbox is removed and the runner's temporary snapshot is deleted on exit, including failure and cancellation; cleanup failures cause the command to fail. The caller must validate the patch against the verified commit and handle publication separately. The result is printed as JSON; the command returns zero only for a completed run.

The runner requires `git`, `tar`, and the Docker Sandboxes CLI. The sandbox must have Git, a POSIX shell, and the tools and dependencies required by the chosen verification command. This workflow has not been smoke-tested against a live Docker cloud sandbox.
