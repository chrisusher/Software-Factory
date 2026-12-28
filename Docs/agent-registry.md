# Agent registry API

The registry shares reusable agent definitions across repositories. Aspire and
the development Bicep template provision the `AgentDefinitions` Cosmos DB
container with partition key `/id` and the private `agent-instructions` blob
container. The API stores each new agent's instruction contents in a blob and
stores the blob path in its Cosmos document as `instructionsBlobPath`. Existing
documents with inline instructions remain readable. The API requires
`ConnectionStrings:Storage` or `AzureWebJobsStorage` to access the container.

| Request | Azure Function | Success |
| --- | --- | --- |
| `GET /api/agents` | `ListAgents` | `200 OK` with an array of definitions sorted by ID |
| `POST /api/agents` | `CreateAgent` | `201 Created` with the stored definition |

Send the key for the named function in the `x-functions-key` header. In
Azure, use each function's own key from its **Function keys** page. Give
registry consumers the `ListAgents` key and give agent authors the
`CreateAgent` key. Host-level keys grant access to both operations. For local
authorization checks, start Azure Functions Core Tools with `--enableAuth`.

The read-only `planner` and workspace-write `implementer` are built into
every registry response. The planner can hand off to the implementer. Their
IDs are reserved.

Send a JSON object to create a definition.

```json
{
  "id": "reviewer",
  "description": "Review changes against the work item.",
  "instructions": "Inspect the diff and flag gaps in behavior or coverage.",
  "workspaceAccessMode": "read-only",
  "allowedHandoffTargets": ["implementer"]
}
```

IDs are 1 to 64 characters. They start with a lowercase ASCII letter or digit
and can also contain hyphens. Description and instructions must contain text.
Workspace access must be `read-only` or `workspace-write`. Handoff targets
default to an empty array. Each target must be a distinct existing agent ID,
and an agent cannot target itself.

Invalid requests, including unknown handoff targets, return `400 Bad Request`.
Duplicate IDs return `409 Conflict`. Both responses include an `error` string.

## CLI

Set `AIFACTORY_API_URL` to the API base URL (defaults to
`http://localhost:7071/`). Set `AIFACTORY_LIST_AGENTS_KEY` to the
`ListAgents` function key and `AIFACTORY_CREATE_AGENT_KEY` to the
`CreateAgent` function key for the operations you need. Keep these keys secret.

```sh
aifactory agents list
aifactory agents create reviewer --description "Review changes" \
  --instructions-file ./reviewer.md --access read-only --handoff-to implementer
```

Repeat `--handoff-to` for multiple targets. The list shows each ID, access
mode, and description. The registry validates IDs and handoff targets. The file contents are uploaded
by the registry API to Blob Storage; the CLI does not need storage credentials.
