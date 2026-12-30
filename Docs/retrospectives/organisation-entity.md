# Organisation entity retrospective

This records implementation and review findings from
[PR #28](https://github.com/chrisusher/Software-Factory/pull/28). The
Organisation CRUD work and the corrections described below are complete;
follow-up improvements remain proposals.

## Findings

- **Validate deserialized nulls.** A non-nullable C# property can still receive explicit JSON `null`. Updating an organisation with a null ID reached `Regex.IsMatch` and threw `ArgumentNullException`. A focused Function test reproduced the failure before the fix and now checks for HTTP 400. Include explicit null cases for required request fields in Function request-flow tests.
- **Reuse shared Function helpers.** The new Organisation Functions initially duplicated JSON response serialization already used by Agent and Device Login Functions. A repository search found the existing implementations, and PR #28 consolidated them in `API/Functions/HttpResponses.cs`. Search existing Function response paths before introducing another helper; keep shared serialization behavior in one place.
- **Keep persistence casing separate from wire casing.** Cosmos uses the CLR property name `AzureDevOpsOrganisationUrl`, while HTTP JSON uses camelCase through web serializer defaults. An explicit Cosmos JSON-name override was unnecessary. Keep the default persistence name unless a storage contract requires a different name, and assert storage and HTTP casing at their own boundaries.
- **Reconcile concurrent PR updates.** A concurrent PR commit landed after the expected branch head was read, so the ref update was rejected. Comparing commit histories preserved the intervening entity diagram before publishing the next change. When a GitHub ref update fails, reread the PR head and compare commits, then rebuild on the latest head instead of retrying with a stale expected SHA.
