# Entity relationships

## Organisation

An `Organisation` represents an Azure DevOps organisation that AI Factory can
connect to. It stores the organisation's Azure DevOps URL, for example
`https://dev.azure.com/chrisusher`.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable AI Factory identifier for the organisation | `id`; partition key |
| `AzureDevOpsOrganisationUrl` | HTTPS URL of the Azure DevOps organisation | `AzureDevOpsOrganisationUrl` |

Organisations are stored in the `Organisations` Cosmos container, partitioned
by `/id`. The identifier is unique within the container and is used by the
Organisation Functions and CLI to address an organisation.

## Other persisted entities

| Entity | Container | Partition key | Relationships |
| --- | --- | --- | --- |
| `AgentDefinition` | `AgentDefinitions` | `/id` | Allowed handoff targets refer to other agent identifiers. |
| `DeviceLoginSession` | `DeviceSessions` | `/id` | A session belongs to an account user and expires after ten minutes. |
| `LoginToken` | `Tokens` | `/userId` | A token belongs to one account user. |
| `AccountUser` | `Users` | `/id` | Belongs to one `Organisation` through `OrganisationId`; owns device login sessions and tokens. |
| `Project` | `Projects` | `/OrganisationId` | Belongs to one `Organisation` through `OrganisationId`. |
| `Factory` | `Factories` | `/ProjectId` | Belongs to one `Project`, identified by `OrganisationId` and `ProjectId`. |
| `WorkItemProvider` | `WorkItemProviders` | `/id` | Identifies a configured work item provider. |
| `WorkItemClaim` | `WorkItemClaims` | `/providerId` | Associates a work item with a provider and claim. |


## Account user

An `AccountUser` is an account that can sign in to AI Factory. `OrganisationId`
references the `Id` of an existing `Organisation`. It is stored as a scalar
reference because Cosmos DB does not enforce cross-container foreign keys; the
user management service validates the referenced organisation on create and
update. Users are stored in their own `Users` container, partitioned by `/id`,
which supports point reads and writes by the stable user identifier.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable account user identifier | `id`; partition key |
| `Email` | Account email used for device login | `Email` |
| `OrganisationId` | Identifier of the owning organisation | `OrganisationId` |

## Project

A `Project` represents an Azure DevOps project that belongs to one AI Factory
organisation. `OrganisationId` references the `Id` of an existing `Organisation`.
Cosmos DB does not enforce cross-container foreign keys, so the project registry
checks the organisation on create and update. Projects are stored in their own
`Projects` container, partitioned by `/OrganisationId` so projects are colocated
by their owning organisation. The Cosmos property name is `OrganisationId`.
Project IDs are unique across the `Projects` container, even though the
partition key is the owning organisation. Single-project read, update, and
delete requests use `/organisations/{organisationId}/projects/{id}` so they
cannot collide with nested factory routes.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable AI Factory identifier for the project | `id` |
| `OrganisationId` | Identifier of the owning organisation | `OrganisationId`; partition key |
| `AzureDevOpsProjectName` | Project name in Azure DevOps | `AzureDevOpsProjectName` |

## Factory

A `Factory` represents a factory configured for one Azure DevOps project.
`OrganisationId` and `ProjectId` together reference the owning `Project`, whose
identity is scoped by its organisation. The registry checks that project on
create and update. Factories are stored in their own `Factories` container,
partitioned by `/ProjectId` so factories for a project share a logical
partition. The Cosmos property name is `ProjectId`. Factory IDs are addressed
with the organisation and project IDs so the project ownership is explicit.
Factory IDs are GUIDs and are checked across the `Factories` container,
including across different project partitions. Project IDs are also checked
across their container before creation. Organisations and users use `/id` as
their partition key, so Cosmos rejects a duplicate ID in either container.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable AI Factory identifier for the factory | `id` |
| `OrganisationId` | Identifier of the organisation that owns the project | `OrganisationId` |
| `ProjectId` | Identifier of the owning project | `ProjectId`; partition key |
| `Name` | Factory display name | `Name` |
