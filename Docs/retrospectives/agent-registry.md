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
