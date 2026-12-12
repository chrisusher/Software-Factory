# Device login retrospective

This records the retrospective from the first CLI device-login feature. The
items below are findings and proposed improvements, not completed changes.

- **CI:** The NUnit suite exercises the CLI, API, EF Core model and repository,
  and Cosmos provisioning. The build workflow runs build and formatting checks
  but does not run the tests. Add `dotnet test AI-Factory.slnx --configuration
  Release --no-build --no-restore` after the build.
- **Conventions:** For this repository, use EF Core with a service/repository
  pattern for persistence, prefer NUnit and `System.Text.Json`, and keep the
  README to initial guidance with detailed documentation in `Docs/`.
- **Cosmos verification:** The device-login tests use EF's in-memory provider
  and inspect the Cosmos model and generated provisioning. They have not tested
  the flow against a live Cosmos account. An opt-in emulator test should cover
  serialization, partition keys, ETag conflicts, and TTL behavior together.
- **Sandbox:** The .NET test runner, formatter, and Blazor build host require
  local socket or named-pipe communication. If blocked by the sandbox, rerun
  the relevant command with the required scoped access rather than repeatedly
  waiting for a task host that cannot connect.
- **Credential review:** The current device-code approval flow does not verify
  account ownership. Anyone who knows an existing user's email can start and
  approve a session. Before tokens are used to protect resources, establish an
  identity-verification mechanism and review rate limiting.
- **Execution:** Once the user supplied enough detail to implement the requested
  flow, the agent should have continued through implementation and verification
  instead of repeatedly returning partial scaffolding.
