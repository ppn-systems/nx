# 520 — An optional proxy per channel account: server and connector

> **Type:** feat
> **Scope:** omnichannel, zalo, deploy
> **Depends on:** none (prompt 515, PR #682, owns migration `0035`; this one uses `0036`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`, `contracts/Nx.Contracts.Identity/Audit/**`
> - `server/**`
> - `satellites/Nx.Connector.Zalo/**`, `satellites/Nx.Satellites.Http/**`, `satellites/Nx.Satellites.Runtime/**`
> - `socket/Nx.Socket/**`
> - `wasm/Nx.Web.ViewModels/Screens/AuditText.cs`, `wasm/Nx.Web.ViewModels/Screens/AuditCategory.cs`, `wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs`, `wasm/Nx.Web/Resources/Strings*.resx` (texts of the new audit rows and state reasons only)
> - `ui/**` (only what a changed contract or a new state reason needs to compile and read well)
> - `deploy/**`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/**`
> - `tests/**`
> - `.agents/skills/omnichannel/**`

Read the `omnichannel`, `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `deploy-and-ci`, `csharp-conventions` and `testing` skills first.

The owner decided on 2026-12-23: an organization admin may assign a proxy to a channel account if they want to. It stays optional. The portal screens are prompt 521; this prompt delivers everything below them.

## Findings (read at `3fd5b8b8`)

1. `omni_channel_account.proxy_url` and `ChannelAccountRecord.ProxyUrl` exist, but nothing ever writes a value. `ZaloSessionBootstrap.RunAsync` reads it and passes a `WebProxy` to the login and the listener.
2. A value that is not a valid URI is ignored there, so the account would connect directly without a word.
3. `ZaloLoginCommandHandler` ignores the proxy: the QR login uses `_clients.Create(null)` and the confirming login passes `null`. The first contact with Zalo, the one that matters most, always leaves from the server's own address.
4. The column is plain text. A proxy password in it would be a stored secret in clear.
5. `RestoreRuntimesAsync` looks only at accounts without a runtime, so a change on a running account would take effect at the next restart.
6. Zalo.Net 1.1.1 passes one `IWebProxy` to its HTTP client and its WebSocket, and keeps it in `ZaloSession.Proxy`. Calls that build a client from the session use it. Its HTTP clients are cached per proxy instance.
7. **Trap.** `SocketsHttpHandler` treats an exception from `IWebProxy.GetProxy`, a `null` result and `IsBypassed == true` as "no proxy" and connects directly. A proxy object that fails must return an address that cannot be reached. Prove it with a test.
8. `GuardedMediaDownloader.IsForbiddenAddress` already classifies internal addresses.
9. The Host has no key it shares with `Nx.Connector.Zalo`: `NX_OMNI_SECRET_KEY` is given to the connector only and must stay so. `ChaChaPageTokenProtector` in `Nx.Infrastructure` is the pattern for a secret written by the Host and read by a connector.

## Design

- **A proxy is an entry of the organization, and an account points to it.** New tenant table (name `omni_egress_proxy`): id, name, kind (`Http`, `Socks5`), host, port, encrypted credentials or null, revision, last check time and outcome, created and updated. `omni_channel_account` gets a nullable `egress_proxy_id` with a foreign key inside the organization; `proxy_url` is dropped, with `ProxyUrl` and every reader. A proxy that an account uses cannot be deleted (`Conflict`).
- **No other kind**: a TLS proxy needs its name for the handshake, and the connector connects by checked address.
- **Credentials are write-only.** Encrypted by the Host with a new optional key `NX_CHANNEL_PROXY_KEY` (Host and `connector-zalo`), bound to organization, proxy, host and port. Replies say only whether credentials exist. Changing host, port or kind requires them again or removes them, so a stored password is never sent to a new address. Share the cipher code with `ChaChaPageTokenProtector` instead of copying it. Without the key a proxy without credentials works, and saving one with credentials answers `Unavailable`.
- **`ChannelCapabilities` gets one field** for proxy support: supported for Zalo personal, unsupported for the Page. The server refuses an assignment for an unsupported platform. No `ChannelKind` branch.

## Tasks

1. Contracts, service, store, handlers and socket client: list (with the accounts' use count and whether credentials can be stored), create or change, delete, assign to or remove from an account, and check. All need `omnichannel.channel_account.manage`, in the handler and in the service. `ChannelAccountWire` carries the assigned proxy id, for managers only (same redaction as the state reason, in replies and events). At most 100 proxies per organization. Validate name, host (name or address, no scheme, path or user part), port and lengths.
2. `StartQrLogin` carries an optional proxy id for a new account. The command row stores the id, never an address or a credential. For a new login of an existing account the server uses the account's own assignment and refuses a differing id. The QR session, the confirming login and the listener use the same proxy. When the scanned account already has a row, a chosen proxy replaces its assignment and "none" keeps it.
3. The connector builds one proxy object per runtime. It resolves the host itself, refuses internal addresses with the existing classifier, and connects to a checked address, so a later DNS answer cannot redirect it. It follows a changed DNS answer within minutes without a restart.
4. **Fail closed.** An assigned proxy that is missing, unreadable, internal or unresolvable never leads to a direct connection. The account goes to `Degraded` with the reason `proxy_unavailable` and the usual restart delay, never to `NeedsRelogin`. A proxy failure during a QR login ends the command with that reason.
5. A changed assignment, address or credential restarts the running account within one sweep: compare proxy id and revision, not a new command. Such a restart is not a fault, does not grow the restart delay, does not fail pending jobs and keeps "one live listener per account". A rename or a check result restarts nothing.
6. Check: a new connector command (its number is permanent, no platform word in the name) opens a connection to the provider through the proxy with a short limit, without any account or session, and stores the outcome on the proxy row: works, unreachable, credentials refused, address not allowed, provider unreachable. One check per proxy at a time, and a rate limit on the packet. No third-party address service.
7. Audit rows for create, change, delete and assignment, with ids only: no name, host, port or user name. Add their texts to the portal, and take the next free `AuditAction` and target-kind numbers from the code.
8. `NX_CHANNEL_PROXY_KEY` in every place the `deploy-and-ci` skill lists. Missing key: a log line, no failed start. `docs/deploy`: what the key does, that it belongs in the backup, and that a lost key means typing the proxy passwords again.
9. Text for `proxy_unavailable` wherever other state reasons are mapped, app and portal.
10. The `omnichannel` skill: remove "per-account egress proxies" from the open questions and record the owner decision with the limits below, short.

## Constraints

- One fixed proxy per account. No rotation, no pools, no automatic change after a provider block: a proxy is not a way around D16 or a ban.
- No host, port, user name or password in a log, an exception text, an audit row or a notification. Zalo.Net and .NET exceptions can contain the proxy address: log through the existing `ErrorDescription` and prove it with a test.
- Every statement is bound to the organization, and the new table gets forced row-level security and the runtime grant.
- Media downloads keep going directly through `GuardedMediaDownloader`, which must not learn a proxy. Say so in the operator documentation.
- No code under `server/` uses `System.Security.Cryptography` (D6).
- No compatibility with older versions; `WireProtocol.Version` stays as it is.
- PR #682 (migration `0035`) and PRs #683 and #684 (portal texts) are open. Keep your portal edits small and merge `master` when asked.

## Definition of done

- [ ] A test with real local HTTP and SOCKS5 test proxies, with and without credentials: QR login, confirming login and listener reach the fake provider only through the proxy
- [ ] For each cause in task 4: no direct connection attempt happens, and the state and reason are as described
- [ ] A name that resolves to an internal address is refused, also when a later answer changes to one
- [ ] Assign, change and remove on a running account each restart it once; a rename and a check do not
- [ ] Two organizations: neither can list, change, assign, check or delete the other's proxy; a member without the permission is refused on every packet
- [ ] The stored row and every reply, log line and audit row are checked for the absence of the password
- [ ] A lost or wrong key, a deleted proxy in use, and the limit of 100
- [ ] Migration, golden files and schema snapshot updated; every command below exits `0`

## Verification

Build every project you changed plus `app/Nx.Desktop` and `wasm/Nx.Web`; build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Connector.Zalo.Tests`, `Nx.Satellites.Http.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests`, `Nx.UI.Tests` (if `ui/` changed) and `Nx.Architecture.Tests`; publish `Nx.Host` and `Nx.Connector.Zalo` with AOT if the container has the tools; run `bash deploy/resolve-features.test.sh`, `bash deploy/remote-deploy.test.sh` and `bash tests/deploy/run.sh`. Say in the PR which integration tests ran only in CI.

## Out of scope

- Portal screens for proxies (521), a proxy for Messenger or push, a proxy for media downloads, allowing proxies on private addresses for self-hosted installations (name it in the PR if you see a need).
