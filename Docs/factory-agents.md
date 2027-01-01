# Factory agents

Factory agents are stored in the `Agents` Cosmos container, partitioned by `/FactoryId`. Their identity is `(FactoryId, Id)`, so each CRUD request includes the owning factory ID in its route. The API verifies the referenced factory exists and does not allow an update to move an agent to another factory. Factory creation leaves the roster empty. Run `factory-agents sync` to upload the repository's `Data/<agent-id>/AGENT.md` definitions and sibling resources to Blob Storage and create any missing roster rows in Cosmos, each linked to its reusable definition ID.

| Request | Function | Success |
| --- | --- | --- |
| `GET /api/factories/{factoryId}/agents` | `ListFactoryAgents` | `200 OK` with an array; `404 Not Found` when the factory does not exist |
| `POST /api/factories/{factoryId}/agents` | `CreateFactoryAgent` | `201 Created` with the generated agent |
| `GET /api/factories/{factoryId}/agents/{id}` | `GetFactoryAgent` | `200 OK` with the agent |
| `PUT /api/factories/{factoryId}/agents/{id}` | `UpdateFactoryAgent` | `200 OK` with the updated agent |
| `DELETE /api/factories/{factoryId}/agents/{id}` | `DeleteFactoryAgent` | `204 No Content` |

All functions use their own function key. Set `AIFACTORY_API_URL` to the API base URL and set the operation-specific `AIFACTORY_CREATE_FACTORY_AGENT_KEY`, `AIFACTORY_LIST_FACTORY_AGENT_KEY`, `AIFACTORY_READ_FACTORY_AGENT_KEY`, `AIFACTORY_UPDATE_FACTORY_AGENT_KEY`, or `AIFACTORY_DELETE_FACTORY_AGENT_KEY`. The CLI calls the Functions API and does not connect to Cosmos DB.

```sh
aifactory factory-agents create factory-id --name "Build agent"
aifactory factory-agents sync factory-id
aifactory factory-agents list factory-id
aifactory factory-agents get factory-id agent-id
aifactory factory-agents update agent-id --factory-id factory-id --name "Build agent v2"
aifactory factory-agents delete factory-id agent-id
```

Sync also requires `AIFACTORY_SYNC_AGENT_KEY`, `AIFACTORY_LIST_AGENTS_KEY`, `AIFACTORY_LIST_FACTORY_AGENT_KEY`, and `AIFACTORY_CREATE_FACTORY_AGENT_KEY`. Pass `--data-dir` to use a different directory of per-agent folders.
