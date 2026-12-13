# Bicep deployment retrospective

This records findings and proposed improvements from creating the development
API deployment. The improvements below are not completed changes.

- **CI validation:** The build workflow checks the solution build and C#
  formatting but does not compile the Bicep deployment or run the NUnit suite.
  Add a Bicep build for `Infra/Environments/Dev/main.bicep` and the test command
  proposed in the [device login retrospective](device-login.md).
- **Bicep formatting:** The initial files used inline object properties, and
  the user requested one child property per line. The Bicep formatter preserves
  inline objects, so add a deterministic check for this layout and run it in
  CI.
- **Cosmos configuration drift:** Container names, partition keys, and TTLs are
  specified in both the Aspire AppHost and the Bicep Cosmos module. Existing
  tests cover the application model and Aspire provisioning, but do not check
  the Bicep deployment against them. Add a focused template test to catch drift.
- **Infrastructure navigation:** The user specified environment entry points
  under `Infra/Environments/` and reusable modules under `Infra/Modules/` after
  implementation started. Document that layout in `Infra/README.md` so future
  infrastructure changes follow the same structure.
