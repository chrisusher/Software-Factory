# Entity identifiers

Use eight-character lowercase alphanumeric IDs for newly created AI Factory entities.
Generate them in the service layer and replace any client-supplied ID on
create. Keep IDs opaque; names and entity types belong in their fields and
relationships, not as prefixes in IDs. Return the generated ID from create
requests and cover its format in create-flow tests. Keep existing IDs usable
until a coordinated data migration is planned.

This convention applies to organisation, account user, project, factory, repo,
factory-agent, and reusable agent-definition records. Fixed workflow identifiers
such as `planner` and `implementer`, and work-item provider type keys, are named
configuration keys rather than generated entity IDs. Device login session and
token IDs, and deterministic work-item claim keys, have security or idempotency
requirements and retain their full cryptographic hashes.

The change affects new records. Existing persisted IDs must not be rewritten
without a deliberate migration that updates references and Cosmos partition
keys together.
