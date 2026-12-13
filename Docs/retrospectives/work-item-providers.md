# Work item providers retrospective

This records findings and proposed improvements from the work item provider
and CLI formatting session. These are not completed changes.

- **Initializer formatting:** Compressed object and anonymous-object
  initializers passed the repository's formatting checks despite the style
  preference in `.editorconfig`. Add a Roslyn diagnostic and code fix, and
  include the diagnostic in CI. Define the intended treatment of single-member
  initializers and collection elements before enforcing it.
- **CI tests:** The build workflow does not run the NUnit suite. The existing
  [device login retrospective](device-login.md) records the command to add.
- **Cosmos model and provisioning:** `WorkItemProviders` was provisioned
  without a corresponding `DatabaseContext` mapping until review. Add a test
  comparing intended application containers and partition keys across the EF
  model and provisioning, accounting for any infrastructure-only containers.
- **Enum placement:** Enums belong in `Shared/Enums`. Add a source-location
  check or analyzer to enforce this. The formatting analyzer targets
  `netstandard2.0` and links its enum source from `Shared`, so the check must
  account for linked source files.
- **Partition-key migration:** Cosmos cannot change a container partition key
  in place. Before migrating claims to `/providerId`, identify a reliable
  source for each existing document's provider ID and validate claim
  preservation. The hashed claim ID alone does not reveal the provider.
