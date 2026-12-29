# Agent handoff architecture retrospective

This records the architecture decision miss across [PR #14](https://github.com/chrisusher/Software-Factory/pull/14), [PR #15](https://github.com/chrisusher/Software-Factory/pull/15), [PR #16](https://github.com/chrisusher/Software-Factory/pull/16), and the correction in [PR #18](https://github.com/chrisusher/Software-Factory/pull/18).

## Decision history

PR #14 established the intended boundary: one agent runs per Azure Pipeline invocation, writes its handoff to the work item, and updates the agent tag to queue the next invocation. That makes each agent's Docker sandbox independent.

PRs #15 and #16 moved handoff execution into a shared sandbox so implementation agents could work in the same workspace and export one verified patch. That was a consequential architecture change, but it was treated as an implementation detail of the runner rather than checked against PR #14's pipeline and isolation contract. The resulting flow ran investigation and implementation sequentially in one pipeline and one sandbox. The user caught the mismatch by inspecting actual runs.

The correction in PR #18 restores the pipeline boundary. An agent returns a structured result; the host CLI validates and writes handoff state to the work item, then changes its agent tag. Azure DevOps starts the receiving agent in a new pipeline invocation and sandbox. The runner owns verification and draft PR publication after the implementation agent completes. No MCP service is needed because the host CLI already owns the work-item provider and the agent only needs to return handoff data.

The staging E2E smoke for work item 781 confirmed the boundary: planner run 489 used sandbox `aifactory-implement-b6eac5c4f420423e9f1bf301547ed074`; implementer run 490 used sandbox `aifactory-implement-54aa0b8a4e08463eb599022a422a99f3`. Both runs succeeded, and run 490 passed runner-owned verification and published [ADO draft PR 21](https://dev.azure.com/chrisusher/Software-Factory/_git/Software-Factory/pullrequest/21).

## Findings

1. **Preserve architecture contracts across follow-up PRs.** Before changing where handoffs execute, compare the proposed boundary with the earlier pipeline contract and state explicitly whether the change preserves or replaces it. Shared filesystem access is not equivalent to a shared agent execution lifecycle.
2. **Test the system boundary that matters.** Unit tests for sequential handoff orchestration can pass while both agents still run in one sandbox. Keep a staging smoke that records the planner and implementer pipeline run IDs and sandbox IDs, and require them to differ before calling the multi-agent flow complete.
3. **Keep orchestration outside the sandbox.** Agent output should describe completion, blocking, or the next handoff. The host runner should validate and persist that result, trigger the next pipeline through the work-item tag, and perform verification and publication with runner credentials.

## Follow-up

The staging smoke now provides evidence for separate pipeline runs and sandbox IDs. Keep those identifiers in the E2E result when changing handoff orchestration so a future shared-sandbox regression is visible in review.
