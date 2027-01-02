# Project memories

Project memories are Markdown notes scoped to an existing Project. They use the
project ID as their owner and are stored in the private `memories` Blob
container. They are not Cosmos entities.

## API

All routes require their Azure Functions key.

| Method | Route | Result |
| --- | --- | --- |
| `POST` | `/projects/{projectId}/memories` | Creates a memory and returns `201 Created` with the complete memory. |
| `GET` | `/projects/{projectId}/memories` | Returns all memories for the project, including Markdown and metadata. |
| `GET` | `/projects/{projectId}/memories/{memoryId}` | Returns one memory belonging to the project. |

Create with JSON containing `categories` (a non-empty array of unique,
non-empty strings), `description` (non-empty string), and `markdown` (non-empty
string):

```json
{
  "categories": ["architecture", "operations"],
  "description": "Local development setup",
  "markdown": "# Local setup\n\nUse the Aspire AppHost."
}
```

The API generates the eight-character lowercase alphanumeric memory ID and UTC
creation date. It sets the project ID from the route. Invalid JSON or input
returns `400 Bad Request`. A missing project or a memory that does not belong
to the requested project returns `404 Not Found`.

## CLI

The CLI sends memory requests to the Functions API; it does not need Blob
Storage credentials. Set `AIFACTORY_API_URL` to the API base URL, then set the
function key for each operation:

| Operation | Environment variable |
| --- | --- |
| Create | `AIFACTORY_CREATE_MEMORY_KEY` |
| List | `AIFACTORY_LIST_MEMORY_KEY` |
| Get | `AIFACTORY_READ_MEMORY_KEY` |

Create from a UTF-8 Markdown file and repeat `--category` for every category:

```sh
aifactory memories create project-id \
  --description "Local development setup" \
  --category architecture \
  --category operations \
  --markdown-file ./local-setup.md
```

List project memories and their metadata, or get one memory with its complete
Markdown body:

```sh
aifactory memories list project-id
aifactory memories get project-id memory-id
```

## Blob layout

Each memory is one blob at `{projectId}/{memoryId}.md` in the private
`memories` container. Its front matter contains `categories`, `description`,
and `createdAt`; JSON string and array values are used as valid YAML values.
The remainder of the blob is the submitted Markdown body. Aspire provisions the
container for local development, and the development Bicep storage module
provisions it with public access disabled.

The API needs `ConnectionStrings:Storage` or `AzureWebJobsStorage` to connect to
Blob Storage. The project relationship is represented by the blob path and API
scope; there is no memory Cosmos container, table, or EF model mapping.
