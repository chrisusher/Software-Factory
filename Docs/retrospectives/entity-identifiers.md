# Entity identifiers

Use eight-character alphanumeric IDs for newly created AI Factory entities.
Generate them in the service layer and replace any client-supplied ID on
create. Keep IDs opaque; names and entity types belong in their fields and
relationships, not as prefixes in IDs. Validate the format at entity boundaries
where clients can submit IDs, and cover the format in create-flow tests.

This convention applies to organisation, account user, project, factory, repo,
and factory-agent records. Fixed workflow identifiers such as `planner` and
`implementer` are named configuration keys, not generated entity IDs. Device
login session and token IDs, and deterministic work-item claim keys, have
security or idempotency requirements and retain their full cryptographic hashes.

The change affects new records. Existing persisted IDs must not be rewritten
without a deliberate migration that updates references and Cosmos partition
keys together.
