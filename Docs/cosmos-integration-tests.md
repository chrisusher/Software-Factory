# Cosmos DB integration tests

The `CosmosIntegration` NUnit category exercises the EF Core repositories against a disposable Azure Cosmos DB Linux emulator started by `Testcontainers.CosmosDb`. The suite exercises CLI login through device-login functions, the service and EF repository, agent-registry functions through Cosmos-backed definitions, and authenticated work-item webhooks through Cosmos-backed claims and a simulated pipeline endpoint. It covers concurrent approvals, agent creation and webhook delivery; token-write recovery; queue failures; document serialization and partition keys; duplicate inserts; ETag conflicts; and actual TTL expiry. Each test uses its own database, which is deleted after the test; the emulator container is removed after the fixture runs. The agent instructions store and Azure DevOps pipeline endpoint are test doubles, not live external services. No Azure account or credentials are needed.

Install a Docker-compatible runtime and grant the test process access to it. The first run must be able to pull the pinned emulator image and Testcontainers' resource-reaper image. Restore and build the solution, then run:

```sh
AIFACTORY_RUN_COSMOS_TESTS=1 dotnet test Tests/Tests.csproj \
  --configuration Release --no-build --no-restore \
  --filter TestCategory=CosmosIntegration
```

The ordinary test run skips these tests unless `AIFACTORY_RUN_COSMOS_TESTS=1` is set. Once enabled, startup or Docker failures fail the tests; they are not silently skipped. Set `AIFACTORY_COSMOS_IMAGE` to an alternate compatible vNext emulator image when testing an image update. The default is pinned by digest for repeatability.

The emulator uses a local HTTP endpoint and does not provide every behavior of the Azure service, including real authentication and authorization. These tests validate the Cosmos provider against the emulator; they do not replace testing against a real Azure Cosmos DB account. The emulator and its port must be isolated from untrusted networks. TTL deletion is asynchronous, so its test waits up to 90 seconds.
