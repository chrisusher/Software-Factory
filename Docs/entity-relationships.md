# Entity relationships

## Relationship diagram

```mermaid
erDiagram
    Organisation ||--o{ AccountUser : owns
    Organisation ||--o{ Project : contains
    Project ||--o{ Factory : configures
    Project ||--o{ Repo : contains
    Project ||--o{ ProjectMemoryBlob : stores
    Factory ||--o{ Agent : contains
    AccountUser ||--o{ DeviceLoginSession : starts
    AccountUser ||--o{ LoginToken : owns
    WorkItemProvider ||--o{ WorkItemClaim : claims

    Organisation {
        string Id PK
        string AzureDevOpsOrganisationUrl
    }
    AccountUser {
        string Id PK
        string OrganisationId FK
        string Email
    }
    Project {
        string Id PK
        string OrganisationId FK
        string AzureDevOpsProjectName
    }
    Factory {
        string Id PK
        string ProjectId FK
        string OrganisationId
        string Name
    }
    Repo {
        string Id PK
        string ProjectId FK
        string Provider
    }
    ProjectMemoryBlob {
        string Id PK
        string ProjectId FK
        string Categories
        string Description
        datetime CreatedAt
        string Markdown
    }
    Agent {
        string Id PK
        string FactoryId FK
        string DefinitionId
        string Name
    }
    DeviceLoginSession {
        string Id PK
        string UserId FK
    }
    LoginToken {
        string Id PK
        string UserId FK
    }
    WorkItemProvider {
        string Id PK
    }
    WorkItemClaim {
        string Id PK
        string ProviderId FK
    }
```

The diagram shows application ownership and references. Cosmos DB does not
enforce these cross-container relationships. `ProjectMemoryBlob` is a logical
record in Blob Storage, not a Cosmos entity; see [project memories](project-memories.md).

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
Organisation Functions and CLI to address an organisation. New organisations
receive an eight-character alphanumeric ID from the API; clients provide the
Azure DevOps URL and must use the returned ID for later requests.

## Other persisted entities

| Entity | Container | Partition key | Relationships |
| --- | --- | --- | --- |
| `Agent` | `Agents` | `/FactoryId` | Belongs to one `Factory`, identified by `FactoryId` and `Id`. |
| `DeviceLoginSession` | `DeviceSessions` | `/id` | A session belongs to an account user and expires after ten minutes. |
| `LoginToken` | `Tokens` | `/userId` | A token belongs to one account user. |
| `AccountUser` | `Users` | `/id` | Belongs to one `Organisation` through `OrganisationId`; owns device login sessions and tokens. |
| `Project` | `Projects` | `/OrganisationId` | Belongs to one `Organisation` through `OrganisationId`. |
| `ProjectMemoryBlob` | `memories` Blob container | N/A | Belongs to one `Project`; stored at `{ProjectId}/{Id}.md`. |
| `Factory` | `Factories` | `/ProjectId` | Belongs to one `Project`, identified by `OrganisationId` and `ProjectId`. |
| `Repo` | `Repos` | `/ProjectId` | Belongs to one `Project`; `Provider` is `ADO` or `GitHub`. |
| `WorkItemProvider` | `WorkItemProviders` | `/id` | Identifies a configured work item provider. |
| `WorkItemClaim` | `WorkItemClaims` | `/providerId` | Associates a work item with a provider and claim. |


## Account user

An `AccountUser` is an account that can sign in to AI Factory. `OrganisationId`
references the `Id` of an existing `Organisation`. It is stored as a scalar
reference because Cosmos DB does not enforce cross-container foreign keys; the
user management service validates the referenced organisation on create and
update. Users are stored in their own `Users` container, partitioned by `/id`,
which supports point reads and writes by the stable user identifier. New users
receive an eight-character alphanumeric ID from the API.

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
The API generates an eight-character alphanumeric ID for every new project,
replacing any submitted ID.
Single-project read, update, and delete requests use `/projects/{id}`. The
globally unique project ID identifies its owning organisation, which the
repository resolves for Cosmos point reads and writes.
Project memories are scoped to this stable project ID and stored in Blob Storage; they do not add a Cosmos container or alter the Project entity.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable AI Factory identifier for the project | `id` |
| `OrganisationId` | Identifier of the owning organisation | `OrganisationId`; partition key |
| `AzureDevOpsProjectName` | Project name in Azure DevOps | `AzureDevOpsProjectName` |

## Project memory

A project memory is a Markdown document associated with one existing Project.
The API validates the project before creating or reading memories, and every read uses the project ID from the route to scope Blob access.
Memory IDs are generated by the server as eight-character lowercase alphanumeric identifiers. Creation dates are generated in UTC.

Memories are stored in the private `memories` Blob container at
`{projectId}/{memoryId}.md`. Categories, description, and creation date are
encoded in Markdown front matter; the submitted Markdown is the document body.
The response includes the memory ID, project ID, categories, description,
creation date, and body. No Cosmos entity or foreign-key mapping is added.
See [Project memories](project-memories.md) for endpoint and request details.

## Factory

A `Factory` represents a factory configured for one Azure DevOps project.
`OrganisationId` and `ProjectId` together reference the owning `Project`, whose
identity is scoped by its organisation. The registry checks that project on
create and update. Factories are stored in their own `Factories` container,
partitioned by `/ProjectId` so factories for a project share a logical
partition. The Cosmos property name is `ProjectId`. Factory item routes use
the unique project ID and Factory ID. The project lookup provides the owning
organisation for repository ownership checks.
The API generates an eight-character alphanumeric ID for every new factory,
replacing any submitted ID.
Organisations and users use `/id` as their partition key, so Cosmos rejects a
duplicate ID in either container.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable AI Factory identifier for the factory | `id` |
| `OrganisationId` | Identifier of the organisation that owns the project | `OrganisationId` |
| `ProjectId` | Identifier of the owning project | `ProjectId`; partition key |
| `Name` | Factory display name | `Name` |

## Repo

A `Repo` represents a source repository configured for one Project. `ProjectId`
references the owning project's stable identifier. Repos are stored in their own
`Repos` Cosmos container, partitioned by `/ProjectId` and identified by the
composite key `(ProjectId, Id)`. The `Provider` enum is constrained to `ADO` or
`GitHub`; JSON uses those string values. Repo Functions and CLI commands use
`/projects/{projectId}/repos` and `/projects/{projectId}/repos/{id}` so every
operation is scoped to its project. The API generates an eight-character
alphanumeric ID for each new repo.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Stable AI Factory identifier for the repo | `id` |
| `ProjectId` | Identifier of the owning project | `ProjectId`; partition key |
| `Provider` | Source repository provider (`ADO` or `GitHub`) | `Provider` |

## Agent

An `Agent` is a factory-owned agent record. `FactoryId` references the `Id` of an existing `Factory`; the registry validates that reference on create, update, and delete. Agents are stored in their own `Agents` container, partitioned by `/FactoryId`, and are identified by the composite key `(FactoryId, Id)`. The API generates an eight-character alphanumeric record ID for each agent and stores its optional `DefinitionId` reference to a reusable Blob definition. Agent routes are nested under the factory: `/factories/{factoryId}/agents` and `/factories/{factoryId}/agents/{id}`. This entity is distinct from `AgentDefinition`, which stores reusable workflow configuration as a Markdown blob in the private `agent-definitions` Blob Storage container. It is not a Cosmos entity.

New reusable agent definitions receive eight-character lowercase alphanumeric IDs when created through the registry API. The built-in `planner` and `implementer` identifiers remain fixed configuration keys. Existing definition IDs continue to work during sync until a coordinated migration is planned.

| Property | Meaning | Cosmos storage |
| --- | --- | --- |
| `Id` | Eight-character Factory agent record ID | `id` |
| `FactoryId` | Identifier of the owning factory | `FactoryId`; partition key |
| `DefinitionId` | Optional ID of the reusable Blob definition represented by this roster entry | `DefinitionId` |
| `Name` | Agent display name | `Name` |
