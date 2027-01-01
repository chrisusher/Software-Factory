# Factory agent route scope retrospective

This records the route correction made while implementing issue #27 in
[PR #37](https://github.com/chrisusher/Software-Factory/pull/37).

## Finding

Use the owning resource ID when a child route can resolve its parent. A Factory
ID identifies the Factory, and the Factory already stores its Project ID. The
agent roster route is therefore `GET /api/factories/{factoryId}/agents`; the
server can resolve the Factory before reading its agent partition. Requiring a
Project ID in the route and CLI duplicated the relationship and made callers
repeat information the Factory already provides.

When a child collection is scoped by a stable owner ID, derive any higher-level
scope from that owner on the server. Test that different Factory IDs return
separate rosters and that a missing Factory returns `404 Not Found`.
