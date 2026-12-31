# 756 — Move the Messenger connector to a current Graph API version

> **Type:** chore
> **Scope:** `satellites/messenger`
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.Connector.Messenger/Configuration/MessengerConnectorOptions.cs`; other files of this connector only if a change between the versions requires it
> - `tests/satellites/Nx.Connector.Messenger.Tests/`
> - `docs/deploy/secrets-and-variables.md`, `docs/deploy/messenger-webhook.md`: only lines that name the version
> - `.agents/skills/omnichannel/reference/messenger.md`: only if a statement becomes wrong

## Context

The connector calls Graph API v21.0. Meta's version table (https://developers.facebook.com/docs/graph-api/changelog/versions/, read 2026-12-31) says v21.0 is available until 2027-01-21. After that Meta normally answers an old version with the oldest one still usable, so replies to customers would run on a version nobody checked. This is a real channel in use.

## Findings

- `MessengerConnectorOptions.cs:36` and `:68` hold the default; `NX_MESSENGER_GRAPH_VERSION` overrides it, but no compose file passes that variable to the container, so the default is what runs.
- Tests: `MessengerConnectorOptionsTests.cs:32` pins the default. The other tests pass a version to the client themselves; they do not have to change.
- The research names v27.0 (2026-11-04) as the newest version, from https://developers.facebook.com/docs/graph-api/changelog/. Not checked by me.

## Tasks

1. List every Graph call of the connector (send, attachment upload, reads, any other) with its fields. Read Meta's changelog and the Messenger Platform changelog for every version after v21.0 and write in the PR what touches these calls: removed fields or tags, changed errors or codes, changed limits, permissions.
2. Set the default to the newest version that is at least one month old and whose changes you could check. Hold the default in one constant, not twice.
3. If a change between the versions touches a call, adapt the call with a test. If it would change what customers receive, or needs a new permission or App Review, stop that part with a `blocked` issue.
4. Update the text that names the version.

Do not call Meta. Do not add the variable to compose.

## Definition of done

- The test of the default pins the new version and fails on the old one.
- `Nx.Connector.Messenger.Tests` (without Docker: `--filter "Category!=Integration"`) and `tests/architecture/Nx.Architecture.Tests` pass, one command at a time.
- The PR holds the table of task 1 with a link per version and says plainly that no message was sent to Meta, and what to check on the real Page after the deploy: text, picture, file, quoted reply, a customer's picture coming in.
- A draft pull request with green `CI gate`.
