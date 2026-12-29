# Enum status values retrospective

This records the preference clarified during the status-string cleanup session. The implementation converted agent results and device-login poll results to enums while preserving their existing JSON values.

- **Fixed domain states:** Represent finite application states with enums instead of comparing or assigning string literals. This applies to lifecycle results such as `completed`, `blocked`, and `handoff`, and device-login states such as `pending`, `approved`, `expired`, and `invalid`. Put shared enums in `Shared/Enums` so services, APIs, CLI code, and tests use the same contract.
- **Wire compatibility:** Keep strings at protocol and persistence boundaries where the external contract requires them. Give enum members explicit serialized names and parse external values into enums at the boundary. Do not spread wire strings into application control flow.
- **Open-ended identifiers:** Agent IDs, target names, provider IDs, and other user-configured values are not enums. Keep those extensible identifiers as strings; enums are for closed sets of states and modes.
- **Verification:** Search new and changed code for comparisons between state properties and string literals, then run the repository verification sequence. Existing format diagnostics do not detect this design choice. A future analyzer could flag comparisons of properties named `Status` to string literals, but a broad rule needs careful scope because HTTP statuses, external values, and test fixtures may legitimately use strings.

The repo's CI workflow already runs the NUnit suite, Release build, and both formatter checks. No CI test-runner gap was found in this session.
