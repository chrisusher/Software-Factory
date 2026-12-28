# Work item investigation

Azure DevOps work item updates are delivered to the API's authenticated webhook. Adding the `ai-factory` tag claims the item once and queues an Azure Pipeline. The pipeline runs the CLI, which sends the work item title and description to Codex in a Docker cloud sandbox and posts the result and status back to the item. Claims are permanent, including when queueing or execution fails; use a new work item for another attempt.

The investigation runs Codex with `gpt-6.1-terra` and high reasoning effort. The Docker account's configured Codex credentials must have access to that model.

## Prerequisites

- An Azure DevOps Services project, an existing Azure Repos Git repository and branch, and permission to create pipeline definitions, service hooks and commits. The setup PAT needs access to those operations; the runtime PAT needs work item read and write access. The Function PAT also needs permission to queue the pipeline.
- A deployed API with Cosmos DB configured and the `WorkItemClaims` container provisioned. Configure `AdoWebhook__Organization`, `AdoWebhook__ProjectId`, `AdoWebhook__PipelineId`, `AdoWebhook__Pat`, `AdoWebhook__Username`, and `AdoWebhook__Password` in the Function app. `AdoWebhook__TriggerTag` defaults to `ai-factory`. Store credentials in a secret store.
- Provision `WorkItemProviders` with partition key `/id` and `WorkItemClaims` with partition key `/providerId`. Cosmos DB does not allow changing a container's partition key in place; an existing `WorkItemClaims` container using `/id` must be migrated to a replacement container, preserving claims and adding their `providerId`, before switching the application to it.
- An Ubuntu 24.04 or later x64 Azure Pipelines agent pool with `curl`, `tar`, and passwordless `sudo`. The pipeline installs the Docker Sandboxes `sbx` CLI. Docker Cloud requires an active Docker Agentic Platform subscription. Sign into the subscribed Docker account and configure the account-scoped Codex OAuth credential once using `sbx --cloud secret set openai --oauth`; sign in with the user's ChatGPT Plus account. See [Docker cloud credentials](https://docs.docker.com/ai/sandboxes/cloud/credentials/).
- A Docker personal access token with cloud sandbox access. Configure `ADO_PAT` and `DOCKER_PAT` as secret pipeline variables and `DOCKER_ID` as a pipeline variable. The PATs and OAuth credentials must belong to accounts with the necessary access.

## Setup

Deploy the Bicep environment and use its `buildsUrl` output. Publish and upload the CLI before running a pipeline (replace ACCOUNT with the deployment's storage account). The script requires PowerShell, .NET, `tar`, and a signed-in Azure CLI:

```sh
pwsh ./Scripts/Publish-Build.ps1 -StorageAccountName ACCOUNT
```

The upload identity needs blob write access. The script uploads a dated archive under `builds/YYYY-MM-DD/` and updates `builds/latest/aifactory-linux-x64.tar.gz` for subsequent pipeline runs; anyone with a blob URL can download it.

Set `ADO_PAT` and `AIFACTORY_WEBHOOK_PASSWORD` in the setup environment. Run:

```sh
aifactory ado-setup --organization ORG --project PROJECT --repository REPO --branch BRANCH \
  --webhook-url https://YOUR-API/api/ado/work-item-updated --webhook-user USER --pool POOL \
  --builds-url https://ACCOUNT.blob.core.windows.net/builds
```

The command commits `.aifactory/investigate.yml` to the selected branch, creates or checks the pipeline, and creates or updates the service hook. It prints the project and pipeline IDs needed for the Function settings. Configure the Function and pipeline variables before adding the trigger tag. The setup account needs permission to update the chosen branch. Re-running setup updates the managed YAML and matching hook; it refuses to overwrite an unmanaged file or a conflicting pipeline.

The webhook uses HTTP Basic credentials. The username and password supplied to setup must match the Function settings. Restrict access to those credentials and use HTTPS. Pipeline setup and sandbox execution should be verified in the target environment before relying on them.

## Operation

Add the trigger tag to an existing work item. The CLI posts a starting comment and sets `ai-factory-running`, followed by a result comment and `ai-factory-completed` or a failure comment and `ai-factory-failed`. Other tags are preserved. Check the Azure DevOps service hook delivery history, Function logs and pipeline run logs when investigating failures. A queueing failure retains the claim even when the queue outcome is unknown; it will not be retried automatically. If the API cannot update the work item, the pipeline logs record that failure.

The webhook and claim workflow use provider-neutral work item references and a queue interface. The CLI investigation workflow uses a work item provider interface; add a provider adapter for future systems without changing the sandbox workflow.
