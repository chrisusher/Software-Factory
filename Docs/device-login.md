# CLI device login

Build the CLI with `dotnet build CLI/CLI.csproj`, then add the resulting
`CLI/bin/Debug/net11.0` directory to your PATH (or invoke `aifactory` from
that directory). For a distributable build, use `dotnet publish CLI/CLI.csproj` and put the
publish directory on your PATH. Sign in with the email address of an existing account:

```sh
aifactory login user@example.com
```

By default, the CLI uses `http://localhost:7071/` for the Functions API and
`http://localhost:5133/frontend/` for the web app. Set `AIFACTORY_API_URL` and
`AIFACTORY_WEB_URL`, or supply `--api-url` and `--web-url`, to override these
addresses. When run locally, the AppHost uses those HTTP ports for its API and
Blazor gateway. In the Aspire dashboard, open the `cli` resource's Terminal view
and enter `login user@example.com`; the resource receives the AppHost's actual
endpoint URLs. Type `help` to list commands or `exit` to close the terminal.
Aspire's resource terminal support is experimental.

HTTPS is required except for loopback development addresses. Use the web app's base path, including
`/frontend/` when hosted by the Aspire Blazor gateway. The CLI displays a URL and
an eight-digit code; enter that code on the web page. Sessions expire after ten
minutes. An approved token expires four hours after approval. The CLI stores the
token and its expiry in `credentials.json` under the user's application-data
folder (`~/.config/aifactory` on Linux), with owner-only permissions on Unix.
Set `AIFACTORY_CONFIG_DIR` to choose another directory. Protect that directory on
Windows using the user's normal profile permissions.

The Cosmos database must be available, and full integrations must be enabled.
Provision `Users` documents with at least `id` and `Email` string fields; the
email must be unique ignoring case. The application uses C# property names for
document fields, except for Cosmos's `id` and `ttl` fields and the `Tokens`
container's existing `/userId` partition key. Existing documents using lower-case
field names must be migrated before switching to this model. Account creation is outside this feature.
The AppHost provisions `Users`, `DeviceSessions` and `Tokens`; `Tokens` uses
`/userId` as its partition key. The AppHost provisions a ten-minute default TTL
for sessions and a four-hour default TTL for tokens. Apply the AppHost provisioning
configuration to existing containers so Cosmos enables TTL for them.
Only token hashes are stored in Cosmos. Expiration is checked independently of
Cosmos's asynchronous TTL deletion.

**Current identity limitation:** the approval page accepts the code without a
separate account authentication step, as requested for this first feature.
Anyone who knows an existing user's email can start and approve a session for
that user. The API's per-instance approval throttle is only a backstop; deploy a
distributed rate limit at the public edge. Add account identity verification
before treating these tokens as proof of account ownership or granting access
to protected resources.
