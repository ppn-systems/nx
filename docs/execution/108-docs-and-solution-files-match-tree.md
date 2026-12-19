# 108 — Make ARCHITECTURE.md, the agent skills and `tests/Nx.Tests.slnx` match the tree on master (second alignment pass)

> **Type:** docs
> **Scope:** `shared: documentation` (`ARCHITECTURE.md`, `.agents/skills/**`), plus one tiny solution-file edit (`tests/Nx.Tests.slnx`). No code, contract, wire, migration, workflow or deploy-file change.
> **Depends on:** `87` (`refactor/87-squash-migrations-into-single-baseline`, open PR). Prompt 87 declares and rewrites every migration-related sentence in the skills and `docs/deploy/README.md` (script numbers, "SHA-256", "next migration is `0002_<slug>.sql`", `0001_baseline.sql`). This prompt must start from `origin/master` **after 87 has merged** and does not restate any of that wording; it only adds a grep check (Definition of done 10) that proves 87 left no stale script number behind. Prompt 89 (`chore/89-ci-supply-chain-and-portal-csp-hardening`) edits `.github/workflows/**`, `.github/dependabot.yml`, `deploy/docker-compose.yml`, `wasm/Nx.Web/README.md`, `wasm/Nx.Web/wwwroot/_headers`, `tests/wasm/Nx.Web.Tests/CspGuardTests.cs`: **no declared path overlaps** (verified with `git diff origin/master...origin/chore/89-ci-supply-chain-and-portal-csp-hardening --stat`; it touches no `.agents/**`, no `ARCHITECTURE.md`, no `.slnx`). Task 5 deliberately removes the `deploy/docker-compose.yml` **line numbers** from a skill so 89's `+6` lines in that file cannot make the skill stale. Prompts 105-107 are server perf prompts and touch no docs.
> **Branch:** `docs/108-docs-and-solution-files-match-tree`
> **Migration:** none. **Contracts / wire:** none (`WireProtocol.Version` unchanged). **New packages:** none.
> **CI:** this PR edits a `.slnx`, so `.github/workflows/ci.yml` runs (it executes `dotnet restore tests/Nx.Tests.slnx` and `dotnet build tests/Nx.Tests.slnx -c Release --no-restore`, `ci.yml:75-76`). That build is the proof for Task 1. All other edits are Markdown.
> **Commit read:** `origin/master` after `git fetch origin master` (every `path:line` below was read with `git show origin/master:<path>`; re-read each line on your branch before editing, line numbers shift if another docs PR merged first, and **match on the quoted text, not the number**).
> **Declared paths:**
> - `ARCHITECTURE.md`
> - `tests/Nx.Tests.slnx`
> - `.agents/skills/avalonia-client/SKILL.md`
> - `.agents/skills/avalonia-client/reference/choose-server-and-multi-server.md`
> - `.agents/skills/avalonia-client/reference/offline-sync-and-storage.md`
> - `.agents/skills/avalonia-client/reference/solution-layout-and-mvvm.md`
> - `.agents/skills/csharp-aot/SKILL.md`
> - `.agents/skills/csharp-aot/reference/build-and-packages.md`
> - `.agents/skills/do-not-do/SKILL.md`
> - `.agents/skills/testing/SKILL.md`
> - `.agents/skills/identity-and-deployment/SKILL.md`
> - `.agents/skills/identity-and-deployment/reference/deployment-topologies.md`
> - `.agents/skills/identity-and-deployment/reference/sessions-provisioning-authz.md`
> - `.agents/skills/chat-domain/SKILL.md`, `.agents/skills/chat-domain/reference/{schema,message-lifecycle,search-retention-oversee}.md`, `.agents/skills/identity-and-deployment/reference/vietnam-pdp-compliance.md`, `.agents/skills/omnichannel/SKILL.md`, `.agents/skills/omnichannel/reference/{contacts-and-merge,inbound-pipeline-and-idempotency}.md` (Task 7 only: the mechanical `org_id` rename)
> - `docs/execution/108-docs-and-solution-files-match-tree.md`
>
> Not declared, do not edit: `AGENTS.md` (verified clean, see Findings 9), `README.md`, `CONTRIBUTING.md`, `SECURITY.md`, `docs/deploy/**` (verified clean, Finding 10), `docs/execution/**` other than this file (historical), every `.cs`, `.csproj`, `Nx.sln`, every other `.slnx`, `.github/**`, `deploy/**`, `Directory.*.props`.

## Context

`AGENTS.md` and `.agents/skills/**` are loaded by every executor and reviewer, and `ARCHITECTURE.md` is the first document a human reads, so a false transport, path, storage rule or RLS setting name sends people to the wrong code. Prompt 88 aligned `AGENTS.md` and the project lists; since then 14 PRs merged (local store purge/encryption, media cache encryption, session vault, portal fixes, FCM, test doubles). This pass fixes what is still false, found by reading the docs against `origin/master`. The most important item is the client data rule: **signing out must not delete local data** (owner rule, already implemented), while two skills still tell implementers to wipe the scope folder on sign-out.

## Findings

Every item is `Verified` on `origin/master` unless marked otherwise.

1. **Solution files.** All paths inside `Nx.sln` (28 production projects, 7 solution folders), `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, `contracts/Nx.Contracts.slnx`, `satellites/Nx.Satellites.slnx`, `server/Nx.Host.slnx`, `ui/Nx.UI.slnx`, `wasm/Nx.Web.slnx` and `tests/Nx.Tests.slnx` exist on disk, and every production `.csproj` is in `Nx.sln`. Test projects are intentionally absent from `Nx.sln` (`AGENTS.md:30`). The one project on disk that is in no solution is `tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj` (`IsTestProject=false`, referenced by `Nx.Application.Tests.csproj` and `Nx.Host.Tests.csproj`, so it already builds transitively). `tests/Nx.Tests.slnx:48-51` lists only `server/Nx.Application.Tests` and `server/Nx.Host.Tests` under `/tests/server/`. No entry points to a missing path. (`Nx.Android`/`Nx.iOS` are only in `Nx.Mobile.slnx` and `Nx.sln`, by design.)
2. **`ARCHITECTURE.md`** (34 lines) names no project that moved. Wrong statements:
   - `ARCHITECTURE.md:8`: `"TCP / WSS (Nalix X25519 + ChaCha20)"`. The only transport is WebSocket on `/ws/`: `AGENTS.md:7`; `server/Nx.Host/Startup.cs:236` is the only `Map*` call (`MapWebSocket<DefaultProtocol>()`); `git grep -nE "MapTcp|TcpSession|ListenTcp" origin/master -- '*.cs'` finds nothing.
   - `ARCHITECTURE.md:27`: `"... (\`Nalix.Codec\`, \`System.Text.Json\` contexts, \`[LoggerMessage]\`) ..."` is incomplete: see Finding 5 for the real logging convention.
   - Missing from the topology diagram (`:5-17`): `satellites/Nx.FCM` (push satellite, `AGENTS.md:15`) and the `wasm/Nx.Web` admin portal (`AGENTS.md:22`). Both exist (`satellites/Nx.FCM/Nx.FCM.csproj`, `wasm/Nx.Web/Nx.Web.csproj`).
   - Everything else checked and correct: `Nx.Sidecar` scope (`:7,23`), `Nx.Connector.*` via inbox/outbox + `LISTEN/NOTIFY` (`:13-16,25`), Email + Password with PBKDF2 and "no external tenant registry and no OIDC" (`:30`, matches `AGENTS.md:20`), SeaweedFS storage (`:11`, matches `AGENTS.md:18`).
3. **Sign-out and local data (owner rule: sign-out never deletes local data; the SQLite store and media cache are kept and encrypted).** Code: `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs:22` ("The file is never deleted by this class (sign-out keeps local data)"); `ui/Nx.UI.Storage/MediaDiskCache.cs:11-15` ("authenticated-encrypted at rest ... evicts by total size and idle age, never on sign-out"); `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs:447` ("only the session token is removed, never local data"); `client/Nx.Client.Sessions/SessionLifecycle.cs:217-219` (sign-out "always deletes the vault entry" only). Stale skill text:
   - `.agents/skills/avalonia-client/SKILL.md:41` ("Signing out wipes exactly that scope.")
   - `.agents/skills/avalonia-client/SKILL.md:67` ("Wipe = delete a folder.")
   - `.agents/skills/avalonia-client/reference/choose-server-and-multi-server.md:74-81` (step 4 "Delete the scope folder and secure-store entries." and "perform the same wipe" for remote wipe / disabled account)
   - `.agents/skills/avalonia-client/reference/offline-sync-and-storage.md:101-102` ("Wipe the scope folder on sign-out, account disable, org admin remote wipe, or server removal.")
   `git grep -nE "DeleteDatabaseKeyAsync|Directory\.Delete" origin/master -- app ui client` shows no production caller that removes a scope folder, so there is no implemented wipe of any kind (remote wipe is **not implemented**; do not describe it as existing behaviour).
4. **Client storage layout is mis-documented.** Real: DB `<appData>/scopes/<scopeKey>/workspace.db` (`ui/Nx.UI.Core/Storage/ClientStoragePaths.cs:51`); media `<appData>/media/<scopeKey>/<objectId:N>` (`ClientStoragePaths.cs:34`, `MediaDiskCache.cs:65,90`), encrypted, default cap 1 GiB per scope and 90-day idle age (`MediaDiskCache.cs:25-28`); `<appData>` = `%LocalAppData%/PPNSystems/Nx` (`ClientStoragePaths.cs:16-19`); `scopeKey` = 16 lowercase hex chars of FNV-1a 64 over `serverId|organizationId|memberId` (`ui/Nx.UI.Core/Models/ServerScopeKey.cs:18-37`). Skills say: `offline-sync-and-storage.md:9` `scopes/<scopeKey>/chat.db`; `:12-13` "Migrations are numbered SQL scripts embedded as resources" (real: `LocalStoreMigrator` applies `LocalStoreSchema.Steps` from `PRAGMA user_version`, `ui/Nx.UI.Storage/LocalStore/LocalStoreMigrator.cs:11-30`); `:89-97` media cache path `scopes/<scopeKey>/media/<file_id>_<variant>`, "TBD defaults: desktop 1 GB, mobile 300 MB", "TBD whether desktop media needs app-level encryption"; `choose-server-and-multi-server.md:64-65` `scopeKey = hex(SHA-256(serverId|orgId|accountId))[0..16]` and `:66-67` "`scopes/<scopeKey>/` containing `chat.db`, `media/`, `drafts` (in DB), and `logs/`".
5. **Logging convention.** `.agents/skills/csharp-aot/SKILL.md:86` says to use `[LoggerMessage]` in `<Project>/Internal/Logging.cs` and "Never scatter `[LoggerMessage]`". Real tree: `[LoggerMessage]` attribute files exist only at `satellites/{Nx.Connector.Zalo,Nx.FCM,Nx.Sidecar}/Internal/Logging.cs` and `server/{Nx.Application,Nx.Handlers,Nx.Host}/Internal/Logging.cs`; **additionally** five feature files use `LoggerMessage.Define` delegates behind `ILogger` extension methods: `server/Nx.Application/Omnichannel/Inbound/InboundFanOutLogging.cs`, `.../Inbox/InboxLogging.cs`, `.../OmnichannelLogging.cs`, `.../Tags/TagLogging.cs`, `server/Nx.Host/Omnichannel/OmnichannelHostLogging.cs` (e.g. `InboxLogging.cs:11-17`). Architecture tests: `LayerDependencyTests.AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles` (`tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:671-738`) bans the `[LoggerMessage` **attribute** outside `<Project>/Internal/Logging.cs` and requires unique explicit `EventId`s **for the attribute only**; `Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma` (`:741-775`) bans direct `ILogger.Log*` calls in `satellites/`. No test constrains `LoggerMessage.Define` files or their `EventId` uniqueness. Also `.agents/skills/csharp-aot/SKILL.md:24` ("logs use `[LoggerMessage]`") and `.agents/skills/do-not-do/SKILL.md:44` ("only with `[LoggerMessage]`") state it as the only way.
6. **TCP is stale in skills.** `.agents/skills/identity-and-deployment/reference/deployment-topologies.md:7` ("Nalix TCP port (+ WebSocket fallback ...)"), `:20-22` ("Nalix TCP: ... no TLS needed on that port ..."), `:23-24` ("WebSocket (fallback for restrictive networks) ..."); `.agents/skills/testing/SKILL.md:58-60` (in-process server built with `MapTcp<TProtocol>().OnPort(port)` and a Nalix `TcpSession`); `.agents/skills/avalonia-client/reference/solution-layout-and-mvvm.md:56` ("wrapping Nalix `TcpSession`/`WebSocketSession`"); `.agents/skills/csharp-aot/SKILL.md:58` ("`MapHandlers` / `MapTcp<T>`"). The real in-process test pattern is `tests/server/Nx.Host.Tests/WireHelloWebSocketIntegrationTests.cs:44-66` (`HostOptions { WebSocketHost, WebSocketPort, WebSocketPath = "/ws/", CertificatePath, MaxConnections }` → `Startup.BuildHost(options, logger, configureExtraHandlers: ...)` → `Application.ActivateAsync`) and `:199` (`new WebSocketSession(transportOptions, wsOptions)`); port helper `AllocateFreeTcpPort()` in that file.
7. **Tenant column / RLS names are wrong in skills** (security-relevant: an executor copying them writes broken RLS). Real: column `organization_id`, table `organization` (`server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql:36,51`), RLS policy `organization_id = current_setting('nx.organization_id')::uuid` (`0001_initial_schema.sql:474-475`), per-transaction pin via `SELECT set_config('nx.organization_id', $1, true);` (`server/Nx.Infrastructure/Persistence/TenancySql.cs:10`), object key `{organizationId:N}/{folder}/{objectId:N}` (`server/Nx.Domain/Storage/StorageDomainPolicy.cs:83-100`). Skills say `org_id` (77 whole-word occurrences in 11 files: `git grep -nw org_id origin/master -- .agents`), `SET LOCAL nx.org_id` (`identity-and-deployment/SKILL.md:46`, `sessions-provisioning-authz.md:82`), global tables "`orgs`, `external_identities`, `schema_migrations`" (`sessions-provisioning-authz.md:78`; `git grep external_identities origin/master -- server` finds nothing; the SQL allowlist is `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs:16-20`, the `organization` table), and object keys `orgs/{org_id}/...` / `{org_id}/...` (`sessions-provisioning-authz.md:88`, `identity-and-deployment/SKILL.md:48`). `chat-domain/SKILL.md:151` and `csharp-aot/reference/aot-patterns.md:24` already use the correct `organization_id`/`nx.organization_id`. (Suspected, not changed here: the "composite PK `(org_id, id)`" claim at `sessions-provisioning-authz.md:76` and `identity-and-deployment/SKILL.md:44`; the executor must NOT rewrite it, only rename the column word.)
8. **Test list.** `.agents/skills/csharp-aot/reference/build-and-packages.md:18` lists test projects but not `tests/server/Nx.Server.TestDoubles`, which `.agents/skills/testing/SKILL.md:44` and `AGENTS.md:39` already list. Also `deployment-topologies.md:57` cites compose line numbers (`(:14)`, `(:30)`, `(:53)`, `(:106)`, ...) and `:66` cites `deploy/docker-compose.yml:2`; prompt 87 already moves `:52` and prompt 89 adds 6 lines, so these numbers rot on merge.
9. **`AGENTS.md`**: every path, project list, `.slnx` list (`:30`), test list (`:39`), `deploy/` list (`:40`), "no Dapper, no ORM" (`:18`), "no external tenant registry, no OIDC" (`:20`), `client/Nx.Socket` (`:7,22`) is correct on master. No edit.
10. **`docs/deploy/**`, `README.md`, `CONTRIBUTING.md`, `SECURITY.md`**: every repo path they cite exists (workflow names `ci.yml deploy.yml deploy-admin.yml packages.yml`, `deploy/remote-deploy.sh`, `deploy/docker/*.Dockerfile`, `scripts/gh-bootstrap-environments.sh`, `wasm/Nx.Web`), and `docs/deploy/README.md:46-49` (cited by `identity-and-deployment/SKILL.md:55`) is still the host-identity section. No stale `app/Nx.Socket` anywhere outside `docs/execution/`: `git grep -nE "app/Nx\.Socket" origin/master -- . ':!docs/execution'` prints nothing. The only `docs/deploy/README.md` change needed (migration wording) belongs to prompt 87.
11. **Searched and found clean (no edit):** "Tenant Registry" / OIDC (only the negations at `AGENTS.md:20` and `ARCHITECTURE.md:30`); `csharp-aot/SKILL.md:88` "IdP claims" is a harmless "never log" list; there is no list of merged prompts or roadmap inside any skill.

## Tasks

Edit only the quoted text; keep surrounding wording, language (skills and `ARCHITECTURE.md` are English) and line wrapping. Make one commit per task (commit messages `docs(<area>): ...`).

**Task 1 — `tests/Nx.Tests.slnx`.** In the `/tests/server/` folder (currently two `<Project>` lines at `:49-50`) add a third line `    <Project Path="server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj" />` after `server/Nx.Host.Tests/Nx.Host.Tests.csproj`. Nothing else in any solution file changes. Run `dotnet build tests/Nx.Tests.slnx -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false` once (single, sequential) to prove it loads; if the environment cannot build it, say so in the PR and let `ci.yml` be the evidence.

**Task 2 — `ARCHITECTURE.md`.**
- `:8`: replace `-->|"TCP / WSS (Nalix X25519 + ChaCha20)"|` with `-->|"WSS /ws/ (Nalix X25519 + ChaCha20)"|`.
- After `:16` (the `MCONN <-- ...` line, before the closing fence) add exactly these three lines:
  ```
      FCM["Nx.FCM<br/>(push delivery satellite)"] <-->|"notification_outbox + LISTEN/NOTIFY"| DB
      FCM -->|"HTTPS (FCM / APNs / WNS)"| PUSH["Push providers"]
      PORTAL["Admin portal<br/>(Blazor WebAssembly static site)"] -->|"WSS (pinned server key)"| HOST
  ```
  (keep the 4-space indentation of the surrounding Mermaid lines). Check the diagram still has valid Mermaid syntax (no duplicate node ids).
- `:27`: replace `using source generators (\`Nalix.Codec\`, \`System.Text.Json\` contexts, \`[LoggerMessage]\`) instead of reflection.` with `using source generators (\`Nalix.Codec\`, \`System.Text.Json\` contexts, \`[LoggerMessage]\` in each project's \`Internal/Logging.cs\`, plus \`LoggerMessage.Define\` delegates in a few feature \`*Logging.cs\` files) instead of reflection.`

**Task 3 — client data rule (Finding 3, 4).**
- `avalonia-client/SKILL.md:41`: `servers. Signing out wipes exactly that scope.` → `servers. Signing out removes only that scope's session token; its local SQLite store and encrypted media cache are kept (owner rule).`
- `avalonia-client/SKILL.md:67`: replace `Wipe = delete a folder.` with `One scope = one database file, so retention and removal act on a single scope.`
- `choose-server-and-multi-server.md:74-81`: replace the whole "Removing a server or signing out" bullet and the "Org admin remote wipe" bullet with:
  ```
  - **Removing a server or signing out:** (this is `AppShellViewModel.SignOutActiveScopeAsync`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`)
    1. Unregister the push token for that scope (best-effort).
    2. Send the sign-out packet.
    3. Dispose the scope (workspace, connection).
    4. Remove only the session token from the vault. **Never delete the scope folder, the SQLite database, its key (`db.key`) or the media cache on sign-out**; they stay on disk, encrypted, so signing in again finds the same data.
    5. Recompute badges.
  - **Org admin remote wipe / account disabled:** not implemented. Do not add deletion of local data without an owner decision (see `offline-sync-and-storage.md`, "Retention and local data").
  ```
- `choose-server-and-multi-server.md:64-65`: `scopeKey = hex(SHA-256(serverId|orgId|accountId))[0..16]` → `scopeKey` = 16 lowercase hex characters of FNV-1a 64 over `serverId|organizationId|memberId` (`ServerScopeKey.Compute`, `ui/Nx.UI.Core/Models/ServerScopeKey.cs`), keep the sentence "Use it for folder names and secure-store prefixes. Never put emails or names in paths."
- `choose-server-and-multi-server.md:66-67`: replace the folder sentence with ``**On disk:** `<appData>/scopes/<scopeKey>/workspace.db` (SQLite, encrypted) and `<appData>/media/<scopeKey>/<objectId:N>` (encrypted media cache); `<appData>` is `%LocalAppData%/PPNSystems/Nx` (`ClientStoragePaths`). Drafts live in the database.`` (delete the `logs/` claim only if `git grep -n "logs" origin/master -- ui/Nx.UI.Core/Storage/ClientStoragePaths.cs` shows no scope `logs` directory; it does not at the time of writing).
- `offline-sync-and-storage.md:9`: `scopes/<scopeKey>/chat.db` → `scopes/<scopeKey>/workspace.db`.
- `offline-sync-and-storage.md:12-13`: `Migrations are numbered SQL scripts embedded as resources and applied at scope open. Store \`user_version\`.` → `Schema steps (\`LocalStoreSchema.Steps\`) are applied at scope open by \`LocalStoreMigrator\` in one transaction, starting from \`PRAGMA user_version\`; a database newer than the app is refused (\`LocalStoreSchemaTooNewException\`).`
- `offline-sync-and-storage.md:89-97` (Media cache) replace with:
  ```
  ## Media cache

  - Per scope: `<appData>/media/<scopeKey>/<objectId:N>`, keyed by object id (`MediaDiskCache`).
  - Files are authenticated-encrypted at rest with a key derived from the scope's database key (`MediaFileCipher`); no decoder or OS handler can open them directly.
  - Eviction by total size per scope (default 1 GiB) and idle age (default 90 days), never on sign-out. Exclude files the user explicitly saved.
  - The presigned URL is never persisted as the key. Re-request on 403/expiry.
  ```
- `offline-sync-and-storage.md:99-102`: rename the heading to `## Retention and local data (Law 91/2025, Decree 356/2025)` and replace the first bullet with: `- The local cache is personal data on a device and stays encrypted at rest (SQLite database and media cache). **Signing out, switching or removing a server does not delete it** (owner rule); only the session token is removed. Deleting local data is a separate, owner-approved feature (none exists today).` Keep the following "Honor server-side retention" bullet (it is implemented: `SqliteLocalWorkspaceStore` purges expired messages).
- `avalonia-client/SKILL.md:134`: change the table cell `media cache, wipe/retention` to `media cache, retention`.

**Task 4 — logging convention (Finding 5).**
- `csharp-aot/SKILL.md:86`: keep the sentence up to "...centralized in `<Project>/Internal/Logging.cs` (...) with globally unique `EventId`s (enforced by `Nx.Architecture.Tests`)." then replace "Never scatter `[LoggerMessage]` across service/middleware classes or pass interpolated strings to `Log*`." with: `` The `[LoggerMessage]` attribute is allowed **only** in `<Project>/Internal/Logging.cs` (`LayerDependencyTests.AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles`); satellites additionally may not call `ILogger.Log*` directly (`Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma`). The established alternative for feature-scoped logs in `Nx.Application` / `Nx.Host` is a feature `*Logging.cs` file (`internal static class`) holding `static readonly Action<ILogger, ..., Exception?>` fields built with `LoggerMessage.Define<...>` (`LogLevel`, `new EventId(<unique id>, nameof(Method))`, message template) behind `ILogger` extension methods (example: `server/Nx.Application/Omnichannel/Inbox/InboxLogging.cs`); no test enforces unique ids for these, so pick an unused `EventId` (grep `new EventId(` in the project first). Never pass interpolated strings to `Log*`. ``
- `csharp-aot/SKILL.md:24`: `logs use \`[LoggerMessage]\`.` → `logs use \`[LoggerMessage]\` or \`LoggerMessage.Define\` (see Logging).`
- `do-not-do/SKILL.md:44`: `Use structured ids only with \`[LoggerMessage]\`` → `Use structured ids only, through \`[LoggerMessage]\` / \`LoggerMessage.Define\` (see \`csharp-aot\` Logging)`.

**Task 5 — transports and test list (Findings 6, 8).**
- `deployment-topologies.md:7`: `Nalix TCP port (+ WebSocket fallback for restrictive networks)` → `Nalix WebSocket \`/ws/\` (the only transport) behind the reverse proxy / Cloudflare Tunnel`.
- `deployment-topologies.md:20-24`: replace the "Nalix TCP" bullet and the "WebSocket (fallback ...)" bullet with one bullet: `- WebSocket (\`/ws/\`, the only transport): TLS (\`wss://\`) terminates at the reverse proxy / Cloudflare Tunnel; Nalix encryption (X25519 + ChaCha20-Poly1305) stays on inside (defense in depth). The client pins the server key after the user confirms the TOFU fingerprint (\`AllowTofu=false\`). TBD: whether to disable inner encryption on WSS for CPU savings, default keep it.` (preserve the existing TBD only if it is still in the removed text).
- `deployment-topologies.md:57`: remove every parenthesised compose line number, e.g. `\`postgres\` (:14)` → `\`postgres\``, `one-shot \`postgres-roles-init\` (:30)` → `one-shot \`postgres-roles-init\``, and so on for `migrate-init`, `host`, `sidecar`, `connector-zalo`, `connector-messenger`, `fcm`, `cloudflared`, `object-storage`, `object-storage-init`. Keep service names and profiles.
- `deployment-topologies.md:66`: `(\`deploy/docker-compose.yml:2\`)` → `(see the header comment of \`deploy/docker-compose.yml\`)`.
- `testing/SKILL.md:58-60`: replace the "In-process Nalix server" bullet with: `- **In-process Nalix server**: build the real host with \`Startup.BuildHost(options, logger, configureExtraHandlers: ...)\` using \`HostOptions { WebSocketHost, WebSocketPort, WebSocketPath = "/ws/", CertificatePath (temp dir), MaxConnections }\`, then \`await runtime.Application.ActivateAsync(...)\`; connect with the Nalix SDK \`WebSocketSession\` (pattern: \`tests/server/Nx.Host.Tests/WireHelloWebSocketIntegrationTests.cs\`). Nx has no TCP transport.` (keep the existing next sentence about free ports and bounded `TaskCompletionSource` waits as its own continuation line).
- `solution-layout-and-mvvm.md:56`: `(wrapping Nalix \`TcpSession\`/\`WebSocketSession\`)` → `(wrapping Nalix \`WebSocketSession\`)`.
- `csharp-aot/SKILL.md:58`: `\`MapHandlers\` / \`MapTcp<T>\`` → `\`MapHandlers\` / \`MapWebSocket<T>\``.
- `csharp-aot/reference/build-and-packages.md:18`: after `\`tests/server/Nx.{Application,Host}.Tests\`,` insert `\`tests/server/Nx.Server.TestDoubles\` (shared in-memory fakes, \`IsTestProject=false\`),`.

**Task 6 — RLS and tenancy names (Finding 7).**
- `identity-and-deployment/SKILL.md:46`: `\`SET LOCAL nx.org_id\` per transaction` → `\`set_config('nx.organization_id', ..., true)\` per transaction (\`TenancySql\`)`.
- `identity-and-deployment/SKILL.md:48`: `object-storage keys (\`{org_id}/...\`)` → `object-storage keys (\`{organizationId:N}/<folder>/{objectId:N}\`, \`StorageDomainPolicy.BuildObjectKey\`)`.
- `sessions-provisioning-authz.md:78`: `(e.g. \`orgs\`, \`external_identities\`, \`schema_migrations\`)` → `(e.g. \`organization\`, \`schema_migrations\`; the SQL allowlist lives in \`SqlTenantIsolationGuardTests\`)`.
- `sessions-provisioning-authz.md:82`: replace the policy sentence with `policy \`organization_id = current_setting('nx.organization_id')::uuid\`. Each unit of work pins the setting with \`SELECT set_config('nx.organization_id', $1, true);\` (transaction-local).`
- `sessions-provisioning-authz.md:88`: `Object storage keys \`orgs/{org_id}/...\`` → `Object storage keys \`{organizationId:N}/<folder>/{objectId:N}\``.

**Task 7 — mechanical column rename.** After Task 6 and only then, in the 11 files listed in Declared paths run exactly: `git grep -lw org_id -- .agents | xargs sed -i -E 's/\borg_id\b/organization_id/g'` (the `nx.org_id` forms are already gone after Task 6; if any `nx.org_id` remains the sed turns it into the correct `nx.organization_id`). Do not touch `OrgId`, `@OrgId`, `orgId`, `orgs`, or `{org:N}`-style text. Review `git diff --stat` shows only `.agents/skills/**` files; skim the diff for broken Markdown tables (column widths do not matter) and for any line that now exceeds readable length in a code fence.

**Task 8 — migration wording left to 87.** Do not edit any sentence about migration script numbers, `0001_baseline.sql`, "next migration", or checksums (prompt 87 owns them). After rebasing on master that contains 87, run the Definition-of-done grep 10; if it prints anything, make the smallest fix to that line and mention it in the PR body.

## Constraints

- `do-not-do`, `review-gates`, `prompt-author`: docs-only; no code, no `.csproj`, no `Nx.sln`, no other `.slnx`. `docs/execution/**` other than this prompt is historical and must not be edited (prompt 88 and 92 mention the old statements; that is fine).
- Plausible wrong fixes to avoid: (1) "fixing" the sign-out contradiction by adding wipe code or a wipe API: the owner rule is the opposite, and prompts 92/93 explicitly forbid it; (2) rewriting `schema.md` or whole skills to match the code: this prompt is surgical, only the quoted lines; (3) changing the code to match the docs (e.g. converting `LoggerMessage.Define` files to `[LoggerMessage]`, which would break the architecture test location rule): document the real convention only; (4) touching `deploy/docker-compose.yml` or `.github/**` (prompt 89 owns them); (5) editing the migration sentences (prompt 87 owns them); (6) adding `Nx.Server.TestDoubles` to `Nx.sln` (it is production-only by `AGENTS.md:30`).
- Language: skills and `ARCHITECTURE.md` stay English; `docs/deploy/**` (Vietnamese) is untouched.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker, not an ad-hoc change. Keep the PR draft; PR body lists, per file, the lines changed and the Finding that justifies each. Attribution lines are added by the session as usual.

## Definition of done

Each check is a command run from the repo root on the final branch; "prints nothing" means empty output and exit status 1 from `git grep`.

- [ ] 1. `git grep -nE "app/Nx\.Socket" -- . ':!docs/execution'` prints nothing.
- [ ] 2. `git grep -nE "Wipe the scope folder|wipes exactly that scope|Wipe = delete|Delete the scope folder|perform the same wipe" -- .agents ARCHITECTURE.md AGENTS.md` prints nothing, and `git grep -n "never delete the scope folder" -i -- .agents/skills/avalonia-client` prints exactly one line.
- [ ] 3. `git grep -nE "TcpSession|MapTcp|Nalix TCP|TCP / WSS|TCP port" -- .agents ARCHITECTURE.md AGENTS.md README.md` prints nothing, except that a line in `nalix-core/SKILL.md` or `nalix-core/reference/*.md` that says TCP is *not* used is allowed (list any such line in the PR body).
- [ ] 4. `git grep -nE "chat\.db|SHA-256\(serverId|<file_id>_<variant>|TBD defaults: desktop 1 GB" -- .agents` prints nothing.
- [ ] 5. `git grep -nwE "org_id" -- .agents` prints nothing; `git grep -nE "nx\.org_id|external_identities|orgs/\{" -- .agents` prints nothing.
- [ ] 6. `git grep -nE "\(:[0-9]+\)|docker-compose\.yml:[0-9]+" -- .agents/skills/identity-and-deployment` prints nothing.
- [ ] 7. `git grep -n "Nx.Server.TestDoubles" -- tests/Nx.Tests.slnx .agents/skills/csharp-aot/reference/build-and-packages.md` prints one line in each file, and `dotnet build tests/Nx.Tests.slnx -c Release` (or the `ci.yml` build step on the PR) finishes with `0 Warning(s), 0 Error(s)`.
- [ ] 8. `git grep -nE "LoggerMessage\.Define" -- .agents/skills/csharp-aot/SKILL.md ARCHITECTURE.md` prints a line in each file, and the `csharp-aot/SKILL.md` Logging text still says the `[LoggerMessage]` attribute is allowed only in `<Project>/Internal/Logging.cs`.
- [ ] 9. `ARCHITECTURE.md` still starts the Mermaid block with `flowchart LR`, contains the node ids `FCM` and `PORTAL`, and `git grep -n "WSS /ws/" -- ARCHITECTURE.md` prints exactly one line.
- [ ] 10. (after 87 is merged) `git grep -nE "0001_initial_schema|migration 000[0-9]|migration \`000[0-9]\`|migrations? 00(0[2-9]|1[0-3])|SHA-256 checksums" -- .agents docs/deploy ':!docs/execution'` prints nothing.
- [ ] 11. `git diff --name-only origin/master...HEAD` lists only paths from Declared paths (no `.cs`, `.csproj`, `Nx.sln`, `.github/**`, `deploy/**`, `docs/execution/` file other than this prompt), and `git diff origin/master...HEAD -- tests/Nx.Tests.slnx` is exactly one added `<Project>` line.

## Verification

```pwsh
# Sequential, single command (only the solution-file proof builds anything):
dotnet build tests/Nx.Tests.slnx -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
# Then run every grep in "Definition of done" 1-11 and paste the (empty) output in the PR body.
```

CI: because `tests/Nx.Tests.slnx` changes, `ci.yml` runs (restore + build of that solution, then the test jobs); the release drafter runs as for any PR. Everything else in the diff is Markdown.

## Out of scope

- Rewriting `chat-domain/reference/schema.md`, `sessions-provisioning-authz.md` or any skill beyond the quoted lines; renaming other pseudo-schema identifiers (table names such as `room_member` vs real names, `@OrgId` parameter style, the "composite PK `(org_id, id)`" claim) — follow-up prompt if the owner wants the illustrative schema reconciled with `0001_baseline.sql`.
- Any wipe-on-sign-out, remote-wipe or "remove account data" implementation (explicitly owner-approved work only).
- Migration wording (prompt 87), CI/workflow/compose text (prompt 89), `docs/deploy/**` (verified clean), `AGENTS.md` (verified clean), `docs/execution/**`.
- Changing logging code or adding an architecture test for `LoggerMessage.Define` `EventId` uniqueness (see Owner question 2).
- Adding `Nx.Server.TestDoubles` to `Nx.sln` or any test project to a production solution.

## Owner questions

1. Remote wipe / "account disabled" currently has no implementation and the skills no longer promise one after this PR. Should a future prompt add an owner-approved "remove local data" action (explicit user command or admin signal), or stay unsupported? Default: unsupported, documented as such.
2. `LoggerMessage.Define` feature files (5 in `Nx.Application`/`Nx.Host`) are outside the `EventId` uniqueness test. Default: document only (this prompt). Alternative: a follow-up test that scans `new EventId(` across `server/` for duplicates.
3. The illustrative SQL in `chat-domain/reference/schema.md` uses table/column names that differ from the real schema beyond `org_id` (not audited here). Default: leave and mention in the PR; a follow-up prompt can regenerate it from `0001_baseline.sql` once 87 has merged.
