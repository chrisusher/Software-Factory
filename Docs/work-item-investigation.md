# Work item investigation

Azure DevOps work item updates are delivered to the API's authenticated webhook. Adding the `ai-factory` tag claims the item once and queues an Azure Pipeline. The pipeline runs the CLI, which loads one agent registry snapshot, clones the configured repository branch into a new Docker cloud sandbox, and runs one Codex agent session. The planner inspects the repository and decides whether to complete, report a blocker, or hand an implementation brief to the implementer. The CLI posts the final result and status back to the item. The initial trigger and each agent-tag change are claimed separately, using the work-item revision to deduplicate handoff events. Claims are permanent, including when queueing or execution fails.

The investigation runs Codex with `gpt-6.1-terra` and high reasoning effort. The Docker account's configured Codex credentials must have access to that model.

## Prerequisites

- An Azure DevOps Services project, an existing Azure Repos Git repository and branch, and permission to create pipeline definitions, service hooks, commits, and pull requests. The setup PAT needs access to those operations; the runtime PAT needs work item read and write access, repository read and contribute access, and permission to create pull requests. The Function PAT also needs permission to queue the pipeline.
- A deployed API with Cosmos DB configured and the `WorkItemClaims` container provisioned. Configure `AdoWebhook__Organization`, `AdoWebhook__ProjectId`, `AdoWebhook__PipelineId`, `AdoWebhook__Pat`, `AdoWebhook__Username`, and `AdoWebhook__Password` in the Function app. `AdoWebhook__TriggerTag` defaults to `ai-factory`. Store credentials in a secret store.
- Provision `WorkItemProviders` with partition key `/id` and `WorkItemClaims` with partition key `/providerId`. Cosmos DB does not allow changing a container's partition key in place; an existing `WorkItemClaims` container using `/id` must be migrated to a replacement container, preserving claims and adding their `providerId`, before switching the application to it.
- An Ubuntu 24.04 or later x64 Azure Pipelines agent pool with `curl`, `tar`, and passwordless `sudo`. The pipeline installs the Docker Sandboxes `sbx` CLI. Docker Cloud requires an active Docker Agentic Platform subscription. Sign into the subscribed Docker account and configure the account-scoped Codex OAuth credential once using `sbx --cloud secret set openai --oauth`; sign in with the user's ChatGPT Plus account. See [Docker cloud credentials](https://docs.docker.com/ai/sandboxes/cloud/credentials/).
- A Docker personal access token with cloud sandbox access. Configure `ADO_PAT`, `DOCKER_PAT`, and `AIFACTORY_LIST_AGENTS_KEY` as secret pipeline variables, and `DOCKER_ID` and `AIFACTORY_API_URL` as pipeline variables. The registry URL must use HTTPS (HTTP is allowed for localhost). The PATs and OAuth credentials must belong to accounts with the necessary access.

## Setup

Deploy the Bicep environment and use its `buildsUrl` output. Publish and upload the CLI before running a pipeline (replace ACCOUNT with the deployment's storage account). The script requires PowerShell, .NET, `tar`, and a signed-in Azure CLI:

```sh
pwsh ./Scripts/Publish-Build.ps1 -StorageAccountName ACCOUNT
```

The publish script produces a self-contained single-file CLI; the investigation copies that executable into the sandbox for the C# handoff tool. Use this published executable when running investigations. The upload identity needs blob write access. The script uploads a dated archive under `builds/YYYY-MM-DD/` and updates `builds/latest/aifactory-linux-x64.tar.gz` for subsequent pipeline runs; anyone with a blob URL can download it.

Set `ADO_PAT` and `AIFACTORY_WEBHOOK_PASSWORD` in the setup environment. Run:

```sh
aifactory ado-setup --organization ORG --project PROJECT --repository REPO --branch BRANCH \
  --webhook-url https://YOUR-API/api/ado/work-item-updated --webhook-user USER --pool POOL \
  --builds-url https://ACCOUNT.blob.core.windows.net/builds
```

The command commits `.aifactory/investigate.yml` to the selected branch, creates or checks the pipeline, and creates or updates the service hook. It prints the project and pipeline IDs needed for the Function settings. Configure the Function and pipeline variables before adding the trigger tag. The setup account needs permission to update the chosen branch. Re-running setup updates the managed YAML and matching hook; it refuses to overwrite an unmanaged file or a conflicting pipeline.

The webhook uses HTTP Basic credentials. The username and password supplied to setup must match the Function settings. Restrict access to those credentials and use HTTPS. Pipeline setup and sandbox execution should be verified in the target environment before relying on them.

## Operation

Add the trigger tag to an existing work item. The CLI posts a starting comment and sets `ai-factory-running`, followed by a result comment and `ai-factory-completed` or a failure comment and `ai-factory-failed`. Other tags are preserved. Check the Azure DevOps service hook delivery history, Function logs and pipeline run logs when investigating failures. A queueing failure retains the event claim even when the queue outcome is unknown; it will not be retried automatically. If the API cannot update the work item, the pipeline logs record that failure.

The webhook and claim workflow use provider-neutral work item references and a queue interface. The CLI investigation workflow uses a work item provider interface; add a provider adapter for future systems without changing the sandbox workflow.

When an agent chooses to hand off, it calls `handoff_work_item` with the recipient, clear instructions, and explicit out-of-scope work (or `None`). The tool first writes those details and the transfer state to a work-item comment, then changes the `ai-factory:<target>` tag. The tag change triggers a new pipeline, which reads the saved state and starts the recipient in a new, completely isolated Docker sandbox. The original sandbox is not shared. The runtime PAT is available to the handoff tool inside the sandbox and must be scoped to the required work item and repository access.

The starting agent defaults to `planner`; pass `--agent ID` to `aifactory investigate` to select another registered agent. Each receiving pipeline reads the original work item and latest accepted handoff instructions and out-of-scope details from the ticket. Agents return a structured completion, blocker, or handoff. The orchestrator enforces registered access modes and allowed targets, rejects repeated or unknown agents and malformed results, and permits at most four handoffs. A blocker marks the investigation failed and is posted to the work item.

For a completed investigation, the runner captures a binary patch against the commit it cloned, then clones the configured target branch outside the sandbox. It verifies that the target is still at the patch's source commit, checks and applies the patch, commits it without running Git hooks, and pushes `ai-factory/work-item-<id>` without force. It opens a draft pull request against the configured target branch, links the pull request to the work item, and posts the pull request URL and result to the ticket. A matching open pull request is reused on retry. Blocked runs, empty patches, source mismatches, and patch-application failures are reported as failed work items without creating a pull request. If the branch push succeeds but pull request creation or work-item linking fails, the branch is preserved and its name is included in the work-item failure comment so a retry can recover.
