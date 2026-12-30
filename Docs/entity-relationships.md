# Entity relationships

## Relationship diagram

The Organisation to Repo hierarchy below captures the intended product model.
Organisation is implemented by this PR; the remaining entities are tracked in
their respective GitHub issues.

```mermaid
erDiagram
    ORGANISATION ||--o{ USER : has
    ORGANISATION ||--o{ PROJECT : owns
    PROJECT ||--o{ FACTORY : contains
    FACTORY ||--o{ AGENT : has
    PROJECT ||--o{ REPO : contains

    REPO {
        string provider "ADO or GitHub"
    }
```

## Organisation

An `Organisation` represents an Azure DevOps organisation that AI Factory can
connect to. It stores the organisation's Azure DevOps URL, for example
`https://dev.azure.com/chrisusher`.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable AI Factory identifier for the organisation | `id`; partition key |
| `AzureDevOpsOrganisationUrl` | HTTPS URL of the Azure DevOps organisation | `azureDevOpsOrganisationUrl` |

Organisations are stored in the `Organisations` Cosmos container, partitioned
by `/id`. The identifier is unique within the container and is used by the
Organisation Functions and CLI to address an organisation.

## Other persisted entities

| Entity | Container | Partition key | Relationships |
| --- | --- | --- | --- |
| `AgentDefinition` | `AgentDefinitions` | `/id` | Allowed handoff targets refer to other agent identifiers. |
| `DeviceLoginSession` | `DeviceSessions` | `/id` | A session belongs to an account user and expires after ten minutes. |
| `LoginToken` | `Tokens` | `/userId` | A token belongs to one account user. |
| `AccountUser` | `Users` | `/id` | Owns device login sessions and tokens. |
| `WorkItemProvider` | `WorkItemProviders` | `/id` | Identifies a configured work item provider. |
| `WorkItemClaim` | `WorkItemClaims` | `/providerId` | Associates a work item with a provider and claim. |

