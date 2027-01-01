# CLI request operations retrospective

This records findings from implementing issue #35 in
[PR #36](https://github.com/chrisusher/Software-Factory/pull/36).

## Findings

1. **Enforce enum placement.** The CLI request operation and resource enums
   were first added under `CLI/`, despite the existing guidance in
   [enum-status-values.md](enum-status-values.md) that shared enums belong in
   `Shared/Enums`. The PR build, format checks, and tests passed before the
   user caught the placement issue; the enums were then moved. This confirms
   the source-location analyzer proposal already recorded in
   [agent-registry.md](agent-registry.md) and
   [work-item-providers.md](work-item-providers.md). Prioritize one analyzer
   for this rule and wire it into the existing formatter CI check rather than
   adding another copy of the proposal.

2. **Assign explicit values to shared enum members.** After moving both
   request enums to `Shared/Enums`, their members still used implicit ordinal
   values. The user requested explicit integer assignments for every member.
   Give shared contract enums explicit values and preserve those assignments
   when members are reordered or added, so a source edit cannot silently
   renumber existing members.

3. **Prepare fresh worktrees for no-restore verification.** The first required
   no-restore build failed because the generated Azure Functions extensions
   project had no assets. Restoring `AI-Factory.slnx` and `API/API.csproj`
   allowed the build to pass. The same gap and proposed skill update are
   already recorded in the Factory-owned agents section of
   [agent-registry.md](agent-registry.md), but
   [repo-verification](../../.agents/skills/repo-verification/SKILL.md) still
   begins with no-restore commands. Add the CI restore prerequisites before
   those commands so a fresh checkout can follow the skill successfully.
