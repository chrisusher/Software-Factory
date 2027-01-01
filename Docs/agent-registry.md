# Agent registry API

The registry shares reusable agent definitions across repositories. Aspire and the development Bicep template provision a private `agent-definitions` Blob Storage container. Each definition, including its instructions and handoff configuration, is stored at `{id}/AGENT.md`; additional resources are stored under the same agent prefix. Agent definitions are not stored in Cosmos DB. The API requires `ConnectionStrings:Storage` or `AzureWebJobsStorage` to access the container.

| Request | Azure Function | Success |
| --- | --- | --- |
| `GET /api/agents` | `ListAgents` | `200 OK` with an array of definitions sorted by ID |
| `POST /api/agents` | `CreateAgent` | `201 Created` with the stored definition |
| `PUT /api/agents/{id}` | `SyncAgent` | `200 OK` after replacing the stored source definition and resources |

Send the key for the named function in the `x-functions-key` header. In Azure, use each function's own key from its **Function keys** page. Give registry consumers the `ListAgents` key and give agent authors the `CreateAgent` key. Host-level keys grant access to both operations. For local authorization checks, start Azure Functions Core Tools with `--enableAuth`.

The repository's initial definitions live in `Data/<agent-id>/AGENT.md`. Each agent folder can also contain resource files and subfolders. The CLI sync command registers the definitions and uploads their resources to Blob Storage, then adds missing roster entries to the selected Factory in Cosmos. The registry API lists only definitions stored in Blob; it does not synthesize built-in definitions.

Send a JSON object to create a definition.

```json
{
  "name": "Review agent",
  "description": "Review changes against the work item.",
  "instructions": "Inspect the diff and flag gaps in behavior or coverage.",
  "workspaceAccessMode": "read-only",
  "allowedHandoffTargets": ["implementer"]
}
```

The API assigns each newly created definition an eight-character lowercase alphanumeric ID and ignores any submitted `id`. Description and instructions must contain text. Workspace access must be `read-only` or `workspace-write`. Handoff targets default to an empty array. Each target must be a distinct existing agent ID, and an agent cannot target itself. `SyncAgent` accepts eight-character IDs for new definitions; the built-in `planner` and `implementer` IDs are reserved, and existing IDs remain valid while their definitions are synced.

Invalid requests, including unknown handoff targets, return `400 Bad Request`. Duplicate IDs return `409 Conflict`. Both responses include an `error` string.

## CLI

Set `AIFACTORY_API_URL` to the API base URL (defaults to `http://localhost:7071/`). Set `AIFACTORY_LIST_AGENTS_KEY` to the `ListAgents` function key and `AIFACTORY_CREATE_AGENT_KEY` to the `CreateAgent` function key for the operations you need. Keep these keys secret.

```sh
aifactory agents list
aifactory agents create --name "Review agent" --description "Review changes" \
  --instructions-file ./reviewer.md --access read-only --handoff-to implementer
aifactory factory-agents sync factory-id
```

Repeat `--handoff-to` for multiple targets. Create prints the generated ID; list shows each ID, access mode, and description. The registry validates handoff targets. The complete definition is uploaded by the registry API to Blob Storage; the CLI does not need storage credentials.

`factory-agents sync` reads one subfolder per agent under `Data/` (or `--data-dir`), with `AGENT.md` as the definition and any other files as that agent's resources. New custom definition IDs in `AGENT.md` must use eight lowercase alphanumeric characters; the built-in `planner` and `implementer` IDs remain reserved configuration keys. It uploads or updates each definition and its resources through the registry API, then creates a Cosmos roster row linked by `DefinitionId` when that definition is not already present for the selected Factory. The roster row gets its own eight-character Cosmos ID. Sync requires the `SyncAgent`, list-factory-agent, and create-factory-agent function keys, exposed as `AIFACTORY_SYNC_AGENT_KEY`, `AIFACTORY_LIST_FACTORY_AGENT_KEY`, and `AIFACTORY_CREATE_FACTORY_AGENT_KEY`. `AGENT.md` has YAML-style front matter for `id`, `name`, `description`, `workspaceAccessMode`, and `allowedHandoffTargets` (a JSON array), followed by the agent instructions as Markdown.
