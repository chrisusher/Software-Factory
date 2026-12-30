# Project entity retrospective

This records implementation and review findings from
[PR #30](https://github.com/chrisusher/Software-Factory/pull/30).

## Findings

- **Keep Cosmos casing independent from HTTP casing.** The Project mapping
  explicitly changed `OrganisationId` to `orgId` to get a lowercase partition
  path, despite the [Organisation retrospective](organisation-entity.md)
  already establishing that Cosmos should keep CLR property names by default.
  The mapping and provisioning now use `/OrganisationId`; HTTP JSON continues
  to use `organisationId`. Keep the EF model JSON-name assertion and generated
  provisioning partition-path assertion aligned with the CLR storage name.
- **Share repeated Function test helpers.** The Organisation and Project
  Function fixtures duplicated the same request factory and response JSON
  reader. They now use `FunctionTestResponses`. Check neighbouring tests for
  existing helpers before copying fixture setup into a new test class.
- **Scope identity to the partition.** Cosmos only enforces item ID uniqueness
  inside a logical partition. With `OrganisationId` as the partition key, a
  project is identified by `(OrganisationId, Id)`. Single-project read, update,
  and delete routes must carry both values. Tests cover the same ID in two
  organisations and a duplicate ID within one organisation.
- **Treat partition ownership as immutable.** Changing a project's
  `OrganisationId` would move it to another logical partition, which Cosmos
  cannot do as an in-place update. The update Function rejects a request whose
  body organisation differs from the route organisation. A future transfer
  operation needs an explicit cross-partition move and its own failure handling.
- **Use CI for the full test suite.** The build workflow runs NUnit after the
  warning-as-error build and formatter checks. The user asked to rely on this
  CI run rather than start the suite locally; the final PR commit passed all
  workflow steps.
