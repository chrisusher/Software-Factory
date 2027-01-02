# CLI request operation contract

CRUD CLI commands use the shared `CliRequestOperation` and
`CliRequestResource` enums in `Shared/Enums/CliRequestOperation.cs`. The CLI
contract in `CLI/CliRequestContract.cs` maps each operation to its HTTP method
and existing Azure Function key environment variable name. Keep literal key
names in command tests as independent expectations so changes to the mapping
cannot silently change the configuration contract.

The remaining operation-related strings are external contract values:

- API route segments in the CLI and Azure Function route attributes define the
  HTTP API paths and must stay compatible with existing clients.
- `AIFACTORY_CREATE_AGENT_KEY` and `AIFACTORY_LIST_AGENTS_KEY` protect the
  agent registry's create/list endpoints. That flow has separate operations
  and key names, so it does not use the CRUD operation contract.
- Project memory CLI commands use the shared operation contract and the
  `Memory` resource. Their Function keys are `AIFACTORY_CREATE_MEMORY_KEY`,
  `AIFACTORY_LIST_MEMORY_KEY`, and `AIFACTORY_READ_MEMORY_KEY`.
- Environment variable names and the `x-functions-key` header are deployment
  and Azure Functions configuration contracts.

Other strings such as CLI command names and JSON property names are user-facing
or wire-format values, rather than operation identifiers passed to shared
request helpers.
