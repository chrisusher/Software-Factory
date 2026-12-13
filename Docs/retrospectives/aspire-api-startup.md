# Aspire API startup retrospective

This records findings and proposed improvements from diagnosing the API
resource in Aspire. The improvements below are not completed changes.

- **CI tests:** The service registration regression test now covers the
  disabled cloud integrations configuration, but the build workflow does not
  run the NUnit suite. Add the test command recorded in the
  [device login retrospective](device-login.md) to CI.
- **Functions diagnostics:** The Functions host reported “No job functions
  found” after the worker failed dependency validation because `DatabaseContext`
  was missing. The missing `functions.metadata` file prompted an incompatible
  SDK change before the worker logs revealed the cause. Add an Aspire
  troubleshooting branch to inspect worker startup exceptions before diagnosing
  function discovery or metadata.
- **Test naming:** The new test initially needed correction to follow the
  `Method_State_ExpectedResult` convention. Add a deterministic analyzer or
  check. Account for existing test names by enforcing it for new or changed
  tests first, or migrate existing names before enforcing it repository-wide.
- **Aspire diagnostics and lifecycle:** An unfiltered resource description
  produced truncated output, and `aspire start` stopped an existing AppHost.
  Document how to check for an existing instance and inspect the affected
  resource and bounded logs before starting or restarting an app.
- **Startup test setup:** The new service registration test initially omitted
  host-provided HTTP client and configuration registrations, causing two test
  failures. If more startup tests are added, consider a shared fixture based on
  the API's actual host registrations to reduce drift.
