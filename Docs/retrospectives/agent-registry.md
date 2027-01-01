# Agent registry retrospective

This reviews the implementation and warning fixes for
[PR #12](https://github.com/chrisusher/Software-Factory/pull/12). The items
below are proposed improvements unless marked as completed.

1. **Run the NUnit suite in CI.** The workflow builds and verifies formatting,
   but does not run tests. This session's 55 passing tests covered registry
   validation, reads, duplicate IDs, and provisioning only on the agent's
   machine. Add `dotnet test AI-Factory.slnx --configuration Release --no-build
   --no-restore` after the build. The device-login retrospective identified
   the same gap, which remains open.
2. **Check a clean build for warnings before opening a PR.** The first PR
   build passed with formatting, Blazor interop, Functions extension restore,
   and vulnerable dependency warnings. The user had to request a second pass.
   The follow-up fixed these and the new Actions run reported zero warnings.
   Add a CI check that fails on build warnings, including restore warnings, so
   successful checks make the warning-free expectation visible.
3. **Exercise Cosmos persistence against an emulator.** Registry tests used
   EF's in-memory provider and inspected the Cosmos model and generated
   provisioning. They did not verify serialization, partitioning, and
   duplicate conflicts against Cosmos together. Extend the opt-in emulator
   coverage proposed in the device-login retrospective to create and read an
   agent and attempt a duplicate insert.
4. **Make Functions authorization checks repeatable.** The session verified
   missing and cross-operation keys with Core Tools and `--enableAuth`, but
   the smoke script lived in a temporary file. Its first attempt used the wrong
   secrets location and its second encountered a UTF-8 BOM. Add a reusable
   host-level integration test that obtains host-generated function keys and
   verifies both endpoints reject the other function's key.
5. **Update verification guidance for Functions restores.** A solution restore
   did not restore the generated Functions extensions project before the
   initial build, causing AZFW0108 and a restore during build. The PR workflow
   now restores `API/API.csproj` separately. Add that prerequisite to the
   repository verification skill for a fresh checkout and keep it aligned
   with CI.
6. **Limit tool discovery output.** The initial GitHub tool discovery printed
   full schemas for many unrelated tools and was truncated. Filter by the
   required operation and print names first, then inspect the selected
   schemas. This preserves context for the issue and verification results.

## Follow-up review

After the first retrospective, the user identified conventions missed in the
PR. Each correction required a separate change and verification run. The
following candidates address those recurring review findings.

1. **Check interface and enum placement.** The registry introduced an enum
   inside `AgentRegistry.cs` and an interface inside the EF repository file.
   The user directed that both belong in `Shared`. Add a Roslyn diagnostic
   that checks declarations against the Shared project and reports new
   violations. Existing interfaces in Services need an explicit baseline or
   a separate migration so adoption does not require unrelated changes.
2. **Check test names.** The user requested
   `METHODNAME_INPUTDESCRIPTION_EXPECTEDOUTPUT` names for the new and
   modified tests. Add a diagnostic for NUnit test methods that checks three
   nonempty underscore-separated components, including parameterized tests.
   Existing test names do not consistently follow this format, so baseline
   them or scope the initial check to changed tests. A reviewer still needs to
   judge whether the components describe the method, input, and result.
3. **Check ordering of new registry entries.** The user separately corrected
   the Aspire container declaration, the Bicep container entry, and the EF
   set and model configuration. PR #28 confirmed alphabetical order as the
   preferred sort key: kebab-case AppHost resource names, then PascalCase
   container names in Bicep, DbSet declarations, and EF model configuration.
   Those lists were sorted in PR #28. Add focused checks for their ordering,
   with a baseline for pre-existing out-of-order entries.
4. **Keep the checks in the normal verification path.** The repository already
   loads its custom Roslyn analyzers through `Directory.Build.targets`, and CI
   runs the build and formatting verification. Integrate C# diagnostics there
   and run the Bicep ordering check in CI. Verify that each check fails on its
   corresponding original mistake and passes on this PR's corrections.

## Factory-owned agents (PR #33)

- **Match the test provider to the persistence boundary.** The initial
  `FactoryAgentFunctionsTests` used EF InMemory for a Function flow backed by
  `DatabaseContext`. That covered registry behavior but skipped Cosmos
  serialization and partition enforcement. After review, the test moved into
  the existing `CosmosIntegrationTests` Testcontainers fixture and reads the
  created and updated item from the `Agents` container using its
  `/FactoryId` partition key. For tests of Cosmos-backed repository and
  Function flows, use this emulator fixture and assert storage behavior at the
  Cosmos boundary. Reserve EF InMemory for tests whose behavior does not rely
  on Cosmos persistence semantics.
- **Prepare fresh worktrees before no-restore verification.** The first
  required build in this worktree failed because NuGet assets were absent and
  the generated Functions extensions project had not been restored. CI already
  restores `AI-Factory.slnx` and then `API/API.csproj` before running no-restore
  commands. Update the repo-verification skill to document those restore steps
  for a fresh checkout, then keep its build, formatter, and test sequence
  unchanged.
