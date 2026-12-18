# 56 — Correct stale statements in the root docs, deploy docs and agent skills

> **Type:** docs
> **Scope:** `shared: documentation and agent skills` (branch `docs/56-docs-and-skills-stale-references`)
> **Depends on:** none. Prompt 52 (concurrent) edits ONE paragraph of `.agents/skills/omnichannel/reference/contract-names.md`; that file is deliberately **not** declared here (see Out of scope). Before the final push run `git fetch origin master && git merge origin/master` and resolve conflicts by keeping both sides (other prompts also touch `AGENTS.md`).
> **Declared paths:**
> - `AGENTS.md`
> - `README.md`
> - `ARCHITECTURE.md`
> - `SECURITY.md`
> - `CONTRIBUTING.md`
> - `docs/deploy/README.md`
> - `docs/deploy/packages.md`
> - `.agents/skills/prompt-orchestrate/SKILL.md`
> - `.agents/skills/prompt-orchestrate/reference/session-prompts.md`
> - `.agents/skills/prompt-author/SKILL.md`
> - `.agents/skills/review-gates/SKILL.md`
> - `.agents/skills/testing/SKILL.md`
> - `.agents/skills/testing/reference/isolation-and-permissions.md`
> - `.agents/skills/do-not-do/SKILL.md`
> - `.agents/skills/csharp-aot/reference/build-and-packages.md`
> - `.agents/skills/chat-domain/SKILL.md`
> - `.agents/skills/chat-domain/reference/schema.md`
> - `.agents/skills/chat-domain/reference/message-lifecycle.md`
> - `.agents/skills/chat-domain/reference/search-retention-oversee.md`
> - `.agents/skills/identity-and-deployment/SKILL.md`
> - `.agents/skills/identity-and-deployment/reference/deployment-topologies.md`
> - `.agents/skills/identity-and-deployment/reference/sessions-provisioning-authz.md`
> - `.agents/skills/identity-and-deployment/reference/vietnam-pdp-compliance.md`
> - `.agents/skills/identity-and-deployment/reference/tenant-registry-contract.md` (deletion only)
> - `.agents/skills/identity-and-deployment/reference/oidc-signin.md` (deletion only)
> - `.agents/skills/avalonia-client/SKILL.md`
> - `.agents/skills/avalonia-client/reference/choose-server-and-multi-server.md`
> - `.agents/skills/nalix-core/SKILL.md`
> - `.agents/skills/nalix-core/reference/hosting-and-transports.md`
> - `.agents/skills/nalix-core/reference/client-lifecycle.md`
> - `.agents/skills/nalix-core/reference/protocol-version.md`
> - `.agents/skills/omnichannel/reference/facebook-messenger.md`
> - `docs/execution/56-docs-and-skills-stale-references.md`
>
> **Not declared (must not change):** `docs/execution/**` other than this file (history), `.agents/skills/omnichannel/reference/contract-names.md` (prompt 52), `.agents/skills/chat-domain/reference/parity-and-lessons.md` (see Suspected), any `.cs`, `.csproj`, `.props`, `.sql`, `.yml` file.

## Context

The code moved faster than the documentation and the agent skills. Server persistence is hand-written Npgsql SQL with hand-written readers (no Dapper); server discovery is a direct Nalix WebSocket TOFU probe (no `/.well-known/nx-chat`, no Tenant Registry, no OIDC); the `I*Store`/`Postgres*Store` god-ports were split by prompts 38, 39 and 51; the dev compose file moved into `deploy/` (PR #72); CI gained AOT-publish and mobile jobs; and the `prompt-orchestrate` skill still encodes workflow rules the owner has since replaced. Agents read these files first, so each stale sentence misleads the next executor. This prompt is **corrections only**: change a sentence to match the code on `origin/master`, delete a passage that describes something that does not exist, and write no new documentation. `AGENTS.md` "Locked Architecture Decisions" keep their meaning; only the wording edits listed in Task 1 are allowed there.

## Findings

All facts read from `origin/master` at commit `138958df16107acef6b62adc65fd283dc473e739d59e6bccfa1661fef61132f6` (fetched when this prompt was authored). Re-run every grep at the start; if a line moved, use the real line, and if a sentence is already fixed, skip it.

### A. Current truth (code)

- Verified: no Dapper anywhere in the build: `git grep -n -i dapper origin/master -- '*.props' '*.csproj' '*.cs'` returns only `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:75` (a package-ownership guard row, code, out of scope). `Directory.Packages.props:24` lists `Npgsql` 10.0.3 only. Hand-written reader mappers: `server/Nx.Infrastructure/Persistence/Chat/ChatDataReaderMapper.cs:17`, `.../Identity/IdentityDataReaderMapper.cs:19`, `.../Omnichannel/OmnichannelDataReaderMapper.cs:18`. `AGENTS.md:18` already says "hand-written `NpgsqlDataReader` mappers (no Dapper, no ORM)" (PR #74).
- Verified: server discovery is a direct WebSocket probe: `client/Nx.Socket/Trust/ServerProbeClient.cs:18-47` (pinned key -> `AllowTofu=false`; unknown host -> `AllowTofuProbe=true`, mapped to `AllowTofu` at `client/Nx.Socket/Session/SocketSession.cs:73`), consumed by `app/Nx.Shell/Services/ServerConnectionGateway.cs:24,66` with `IKnownHostStore` (`:28`); outcomes in `contracts/Nx.Contracts.Common/ServerProbeStatus.cs:9-18` (includes `HostKeyMismatch = 2`). The only Sidecar routes are `/healthz` (`satellites/Nx.Sidecar/Program.cs:66`), `/storage/presign` (`Endpoints/PresignEndpoints.cs:25`), `/storage/objects/...` (`Endpoints/LocalObjectStorageEndpoints.cs:54`) and the Facebook webhook. There is no `.well-known` route and no discovery document.
- Verified: there is no Tenant Registry and no OIDC in code: `git grep -n -i -E "TenantRegistry|IOidcTokenVerifier|SandboxOidc|OidcJwt|jwks|well-known" origin/master -- server satellites client app contracts wasm tests ':!*.md'` returns nothing relevant (the only hits are the English phrase "well-known file paths" in `ui/Nx.UI.Core/Storage/ClientStoragePaths.cs:11` and the doc comments quoted under Suspected). Sign-in is pre-provisioned Email + Password using Nalix PBKDF2 (`server/Nx.Application/Identity/IdentitySessionService.cs`, `MemberAccountService.cs`), per `AGENTS.md:20`. Session token = opaque value minted by `SessionToken.Mint()` with only its hash stored (`IdentitySessionService.cs:142,193-198,316`).
- Verified: the god-stores are gone. `git grep -n -E "I?(Chat|Identity|Omnichannel)Store|Postgres(Chat|Identity|Omnichannel)Store" origin/master -- AGENTS.md README.md ARCHITECTURE.md docs ':!docs/execution' .agents` returns only `.agents/skills/omnichannel/reference/contract-names.md:7` (excluded, prompt 52). Current structure: narrow `Postgres*Store` classes under `server/Nx.Infrastructure/Persistence/Chat/` (e.g. `PostgresRoomStore.cs`, `PostgresMessageSearchStore.cs`), `Persistence/Identity/` (`PostgresMemberDirectory.cs`, `PostgresDeviceSessionStore.cs`, `PostgresOrganizationRoleStore.cs`, ...) and `Persistence/Omnichannel/` (`PostgresConversationStore.cs`, `PostgresInboundMessageStore.cs`, ...), composed in `server/Nx.Host/Composition/{ChatComposition,ChatStores,OmnichannelComposition,OmnichannelStores}.cs`.
- Verified: the dev compose file is `deploy/docker-compose.dev.yml`; the repository root has no compose file (`git ls-tree --name-only origin/master` lists none). `AGENTS.md:40`, `README.md:43-47`, `docs/deploy/README.md:28-33`, `.agents/skills/testing/SKILL.md:57` and `.agents/skills/identity-and-deployment/reference/deployment-topologies.md:57` are already correct; **no stale root-compose reference remains outside `docs/execution/`** (`git grep -n "docker-compose" origin/master -- AGENTS.md README.md ARCHITECTURE.md docs ':!docs/execution' .agents`). Item left in this topic: `deployment-topologies.md:55-70` service list (Task 9).
- Verified: CI is `.github/workflows/ci.yml`: job `build-and-test` named `Build & Test (${{ matrix.os }})` on `ubuntu-latest` and `windows-latest` (`:35-42`), restoring and building `tests/Nx.Tests.slnx` (`:75-76`) then running 11 test projects (`:84-94`: Architecture, Contracts, Application, Sidecar, Host, FCM, Connector.Zalo, Socket, Client.Sessions, UI, Web; the `Category!=Integration` filter applies on Windows to Application/Sidecar/Host/Zalo, `:83`); job `aot-publish` named `Native AOT publish (${{ matrix.name }})` with five legs Nx.Host, Nx.Sidecar, Nx.Connector.Zalo, Nx.Connector.Messenger, Nx.FCM (`:96-113`); job `mobile-heads` named `Mobile head (${{ matrix.name }})`, Android on every run and iOS only on `workflow_dispatch` (`:149-161`).
- Verified: actual folders (`git ls-tree --name-only origin/master`): `.agents .github app client contracts deploy docs satellites scripts server tests ui wasm` plus root files; `tests/` contains 11 test projects plus the helper project `tests/server/Nx.Server.TestDoubles`: `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, `tests/client/{Nx.Client.Sessions.Tests,Nx.Socket.Tests}`, `tests/contracts/Nx.Contracts.Tests`, `tests/satellites/{Nx.Connector.Zalo.Tests,Nx.FCM.Tests,Nx.Sidecar.Tests}`, `tests/server/{Nx.Application.Tests,Nx.Host.Tests}`, `tests/wasm/Nx.Web.Tests`. Solutions: `Nx.sln` plus `app/{Nx.Desktop,Nx.Mobile}.slnx`, `contracts/Nx.Contracts.slnx`, `satellites/Nx.Satellites.slnx`, `server/Nx.Host.slnx`, `tests/Nx.Tests.slnx`, `ui/Nx.UI.slnx`, `wasm/Nx.Web.slnx`.
- Verified: deployment after prompt 46 is documented correctly in `docs/deploy/README.md:35-55` and matches `deploy/docker-compose.yml:41,45,63,123,159,193` (`NX_DB_RUNTIME_PASSWORD`, `NX_MIGRATE_ONLY`, role `nx_runtime`) and `deploy/.env.example:15`; `docs/deploy/secrets-and-variables.md:33,97` agree. **Consistency check only; do not rewrite these sections.** The one inconsistency: `fcm` is a shipped service (`deploy/docker-compose.yml:182`, profile `push`; `.github/workflows/packages.yml:26` `ALL_SERVICES` has five entries including `fcm`, `:15` offers it) but `docs/deploy/README.md:6,14` and `docs/deploy/packages.md:6,11,21-23` still say four images / "nx-fcm dành riêng, chưa có" / "ví dụ fcm" as a future service.

### B. Stale statements (each: stale text location -> required correction)

**B1. Dapper / Dapper.AOT (8)**
1. `.agents/skills/chat-domain/SKILL.md:10` ("Npgsql / Dapper.AOT") -> "Npgsql, hand-written SQL and readers".
2. `.agents/skills/chat-domain/SKILL.md:70-72` ("Dapper.AOT for mapping ... Verify the exact Dapper.AOT enablement attribute") -> "Npgsql + hand-written SQL with hand-written `NpgsqlDataReader` mappers (`server/Nx.Infrastructure/Persistence/*/*DataReaderMapper.cs`); all SQL parameterized; `NpgsqlDataSource` singleton"; drop the Dapper verification sentence.
3. `.agents/skills/chat-domain/SKILL.md:139` ("Npgsql/Dapper.AOT query shapes") -> "Npgsql query shapes".
4. `.agents/skills/chat-domain/reference/schema.md:334-340` heading "Npgsql / Dapper.AOT rules" and the Dapper bullet -> heading "Npgsql rules"; delete the Dapper.AOT bullet; keep the other bullets (the row-mapping bullet keeps its text but must not say "records for Dapper").
5. `.agents/skills/do-not-do/SKILL.md:32` ("Npgsql + hand-written SQL / Dapper.AOT") -> "Npgsql + hand-written SQL and readers".
6. `.agents/skills/testing/SKILL.md:85` ("Mocking Npgsql or Dapper") -> "Mocking Npgsql".
7. `ARCHITECTURE.md:9` diagram node "Npgsql + Dapper.AOT" -> "Npgsql, hand-written SQL".
8. `ARCHITECTURE.md:27` generator list (`Nalix.Codec`, `Dapper.AOT`, ...) -> remove `Dapper.AOT`.

**B2. Discovery document, Tenant Registry, OIDC (the largest group; all contradict `AGENTS.md:9-13,20`)**
9. `ARCHITECTURE.md:7` edge label "HTTPS: discovery, presign" -> "HTTPS: presign".
10. `ARCHITECTURE.md:28-31` heading "Organization isolation & Tenant Registry verification" and bullets "Google / Microsoft Entra OIDC ... ITenantRegistry" and "Clients verify server Tenant Registry activation" -> heading "Organization isolation & server key pinning"; bullet 2 = "Sign-in is Email + Password for members pre-provisioned by organization admins (PBKDF2-HMAC-SHA512); there is no external tenant registry and no OIDC"; bullet 3 = "Clients probe the Nalix WebSocket (TOFU), show the server key fingerprint, and pin the X25519 key (`AllowTofu = false` afterwards)".
11. `README.md:9` ("discovery flow, Tenant Registry activation verification") -> "a 'choose server' flow that probes the server over Nalix WebSocket, confirms its key fingerprint (TOFU), and pins its public key".
12. `SECURITY.md:16` ("Clients verify Tenant Registry server activation and pin") -> "Clients confirm the server key fingerprint on first connect (TOFU) and pin the server public key (`AllowTofu = false`) afterwards."
13. `CONTRIBUTING.md:13` ("webhooks, file presign, and server discovery") -> "webhooks, file presign, and `/healthz`" (matches `AGENTS.md:9-13`).
14. `.agents/skills/nalix-core/SKILL.md:16-17` ("and `/.well-known/nx-chat` discovery") -> "and `/healthz`" (the surrounding sentence lists FB webhooks and S3 presign).
15. `.agents/skills/nalix-core/SKILL.md:45` ("key from the Tenant Registry-verified server record, `AllowTofu = false`") -> "the key pinned in `IKnownHostStore` after the user confirmed the TOFU fingerprint, `AllowTofu = false`".
16. `.agents/skills/nalix-core/SKILL.md:113` ("The key comes only from the Tenant Registry-verified record") -> "The key comes only from the TOFU probe the user confirmed (`IKnownHostStore`), never typed or pasted".
17. `.agents/skills/nalix-core/SKILL.md:119` ("Long DB/Tenant Registry work") -> "Long DB work".
18. `.agents/skills/nalix-core/reference/hosting-and-transports.md:14` (`.well-known` discovery) -> remove it from the Sidecar list; `:78` ("register the next key with Tenant Registry") -> rewrite the rotation step as "clients must re-confirm the new fingerprint (`HostKeyMismatch`); admin-portal deployments also update `ADMIN_SERVER_PUBLIC_KEY` (`docs/deploy/README.md:49`)".
19. `.agents/skills/nalix-core/reference/client-lifecycle.md:24,113-117` (key "from the Tenant Registry-verified server record", discovery flow on `Nx.Sidecar`, "refresh the record from Tenant Registry") -> pinned key comes from `IKnownHostStore` after the TOFU confirmation (`client/Nx.Socket/Trust/ServerProbeClient.cs`); on handshake failure with a pinned key go to `Rejected` with a security message (`ServerProbeStatus.HostKeyMismatch`), never auto-accept; delete the "refresh from Tenant Registry / vouches" sentences.
20. `.agents/skills/nalix-core/reference/protocol-version.md:62` (discovery document exposing version info) -> delete the sentence; version is negotiated only by `WireHello`/`WireHelloReply`.
21. `.agents/skills/avalonia-client/SKILL.md:9,26-27,43-46,69,103,135` (discovery document, Tenant Registry check, IdP OAuth, "serverId", "existing Tenant Registry chat") -> HTTP allowed only for presigned upload/download URLs; "Only verified servers" = server added after a Nalix WebSocket probe plus user confirmation of the fingerprint, key pinned with `AllowTofu = false`, mismatch is a hard stop; delete the "Server identity = Tenant Registry serverId" and "Sign-in via system browser + PKCE" decision rows (`:69,71`); drop "at parity with the existing Tenant Registry chat" (`:103`); fix the front-matter and `:135` trigger text to match.
22. `.agents/skills/avalonia-client/reference/choose-server-and-multi-server.md` (whole flow: `:3-4,12-25,40-83,99-102` discovery document at `/.well-known/nx-chat`, activation statement, Tenant Registry online check, `serverId`) -> rewrite the flow description to the real one: normalize endpoint -> `ServerProbeClient.ProbeAsync` -> statuses of `ServerProbeStatus` (`contracts/Nx.Contracts.Common/ServerProbeStatus.cs:9-18`) -> fingerprint confirmation -> pin in `IKnownHostStore` -> sign in with Email + Password. Delete the discovery-document field table, the activation-signature steps, and the Tenant Registry error rows. Keep the multi-server/account scoping, badges and notification sections unchanged.
23. `.agents/skills/identity-and-deployment/SKILL.md`: delete the OIDC and Tenant Registry material that contradicts line 16 of the same file and `AGENTS.md:20`: front-matter `:4-10` (OIDC, `ITenantRegistry`, activation, discovery document) -> keep only the real triggers; trust chain `:26` ("or OIDC"); `:30-42` "Non-negotiables - Sign-in" keep only the Email + Password and pre-provisioned bullets (`:33-34`) and delete the OIDC/PKCE/nonce/`IOidcTokenVerifier`/`SandboxOidcVerifier`/Entra/Google bullets and the Tenant Registry sentence `:42`; delete the whole section `:44-50` "Tenant Registry registry"; `:66` ("bound to the invited email + first IdP identity" -> "bound to the invited email"); `:71` delete "Server must be activated with Tenant Registry before it serves sign-ins"; `:72` replace "discovery document (`/.well-known/nx-chat`)" -> "`/healthz`" (list = webhooks, file presign/upload/download, `/healthz`); `:73` delete "and activation proof ... rotation = re-activation" keeping the identity-key-volume sentence (volume `nx_host_identity`, `docs/deploy/README.md:46-49`); `:74` delete "Discovery doc advertises `wire_protocol_version`" keeping the `WireHello` mismatch sentence; `:81,85,86` delete decision rows for IdP tokens, Tenant Registry root key and fail-closed registry; `:90-92` delete Entra/`ValidateIssuer`/`aud` anti-patterns; `:98` drop "IdP"; `:104-105` delete the two reference rows; `:115` delete "Activation-proof signature algorithm: ECDSA P-256 ...".
24. Delete `.agents/skills/identity-and-deployment/reference/tenant-registry-contract.md` and `.../oidc-signin.md` (`git rm`): both document a service and a flow that do not exist in code (finding A, no matches in server/client/contracts).
25. `.agents/skills/identity-and-deployment/reference/deployment-topologies.md:8,21,38,42,70,75-112` (Sidecar row lists `/.well-known/nx-chat`; "Tenant-Registry-signed discovery doc"; control plane "lives in Tenant Registry"; "Signs in (OIDC + Tenant Registry)"; first-run wizard "enter Tenant Registry activation code"; the `GET /.well-known/nx-chat` discovery-document section and its verification steps) -> Sidecar row = "Facebook webhooks, file presign/upload/download, `/healthz`"; replace each remaining Tenant Registry/OIDC mention by the TOFU pinning flow or delete the sentence; delete the discovery-document section. Do not touch SaaS routing, backups or upgrade text.
26. `.agents/skills/identity-and-deployment/reference/sessions-provisioning-authz.md:22,40-43,52` ("Tenant Registry" revocation trigger, "parity with existing Tenant Registry chat", `Entitlements.Seats` from Tenant Registry) -> delete the Tenant Registry revocation trigger and the seats-from-registry rule; drop the "parity with existing ..." parentheticals.
27. `.agents/skills/identity-and-deployment/reference/vietnam-pdp-compliance.md:12,13,62,75,77,100` (Tenant Registry data-flow rows and bullets) -> delete those rows/bullets/words so the controller/processor table and checklist list only real flows (IdP rows are also stale: remove "IdP" where it refers to Google/Entra sign-in; keep push/Facebook/Zalo/S3 flows).
28. `.agents/skills/omnichannel/reference/facebook-messenger.md:10` ("`/.well-known/nx-chat` discovery") -> "and `/healthz`".
29. `.agents/skills/review-gates/SKILL.md:34` ("answers a smoke check (handshake or discovery)") -> "(WebSocket handshake or `GET /healthz`)"; `:97` ("auth/Tenant Registry, key pinning, discovery") -> "auth, key pinning (TOFU)".
30. `.agents/skills/testing/SKILL.md:26,35,76` and `.agents/skills/testing/reference/isolation-and-permissions.md:14` (Tenant Registry fakes, Google/Entra, "Tenant Registry contract" failure modes, global Tenant Registry cache) -> delete the Tenant Registry / Google / Entra mentions and the matrix row `:76` rewritten to "Auth | wrong password and unknown org/email take the same path (constant-time dummy verification), deactivated member denied, session rotation and revoked-token reuse".
31. `.agents/skills/chat-domain/SKILL.md:11,84,143`, `.agents/skills/chat-domain/reference/message-lifecycle.md:13`, `.agents/skills/chat-domain/reference/search-retention-oversee.md:77`, `.agents/skills/chat-domain/reference/schema.md:4,343` (auth/Tenant Registry trigger text; "Tenant Registry 'group' maps here"; "as Tenant Registry chat's oversee does"; "Tenant Registry registration" tables; "Tenant Registry migration") -> delete each Tenant Registry phrase, keeping the rest of the sentence (e.g. `:84` "One model. Auto-groups = managed channels ...").
32. `.agents/skills/csharp-aot/reference/build-and-packages.md:10` ("+ S3 + Tenant Registry") -> "+ S3"; `:12` Sidecar row "`/.well-known/nx-chat`" -> "`/healthz`".

**B3. Repository layout and CI (stale file lists)**
33. `AGENTS.md:39` `tests/` bullet omits `satellites/Nx.{Sidecar,Connector.Zalo,FCM}.Tests` and `server/Nx.Server.TestDoubles` -> `tests/`: `architecture/Nx.Architecture.Tests`, `contracts/Nx.Contracts.Tests`, `server/Nx.{Application,Host}.Tests`, `server/Nx.Server.TestDoubles` (shared in-memory fakes, not a test project), `satellites/Nx.{Sidecar,Connector.Zalo,FCM}.Tests`, `client/Nx.{Socket,Client.Sessions}.Tests`, `app/Nx.UI.Tests`, `wasm/Nx.Web.Tests`.
34. `AGENTS.md:34` the `.slnx` list omits `wasm/Nx.Web.slnx` -> add it (wording only).
35. `README.md:20` `client/` row lists only `Nx.Socket` -> "Nalix client transport and session lifecycle (`Nx.{Socket,Client.Sessions}`)"; `README.md:26` `tests/` row is generic and correct, leave it.
36. `.agents/skills/csharp-aot/reference/build-and-packages.md:3` ("Nothing here exists yet. These are the rules for when the build files are created") -> "These are the rules for the build files; if an ADR changes the layout, the ADR wins and this file is updated in the same PR."
37. `.agents/skills/csharp-aot/reference/build-and-packages.md:14,16` -> `ui/Nx.UI.{Core,Storage,Showcase,ViewModels,Components}` (Storage and Showcase rows follow `AGENTS.md:7`/`avalonia-client/SKILL.md:86-88`: `IsAotCompatible=true` as for Core) and add a `satellites/Nx.FCM` entry to `:13` (`PublishAot=true`); `:16` test list -> same list as item 33 (xUnit 2.9.x, not AOT).
38. `.agents/skills/testing/SKILL.md:44` project list -> same list as item 33 (replace the stale "`client/Nx.Socket.Tests`, and `app/Nx.UI.Tests`" tail).
39. `.agents/skills/review-gates/SKILL.md:22-23` test project names list omits Sidecar/Zalo/FCM/Client.Sessions/Web tests -> list all 11 test projects and say "plus the CI matrix"; Gate 2 `:32-36` -> add one sentence: "CI runs `Native AOT publish (<project>)` for Nx.Host, Nx.Sidecar, Nx.Connector.Zalo, Nx.Connector.Messenger and Nx.FCM (`.github/workflows/ci.yml:96-113`), and `Mobile head (android)` on every run; `Mobile head (ios)` runs only on manual dispatch (`:149-161`)".
40. `.agents/skills/review-gates/SKILL.md:28` ("CI green is the gate") -> add the exact check names: "`Build & Test (ubuntu-latest)`, `Build & Test (windows-latest)`, five `Native AOT publish (...)` jobs and `Mobile head (android)` must pass".
41. `docs/deploy/README.md:10` ("CI `ci.yml` chỉ build/test") -> "CI `ci.yml` chỉ build, test, kiểm tra Native AOT publish và build mobile head (không build image)" (Vietnamese stays Vietnamese).
42. `docs/deploy/README.md:6,14` and `docs/deploy/packages.md:6,11,21-23` (four images; `nx-fcm` "dành riêng, chưa có"; "Thêm service mới (ví dụ fcm)") -> five images including `nx-fcm` (`packages.yml:26`); services list in `packages.md:11` gains `fcm`; replace the section "Thêm service mới (ví dụ fcm)" with a generic "Thêm service mới" that no longer names `fcm` as an example of a service not yet added (the three steps stay).
43. `.agents/skills/identity-and-deployment/reference/deployment-topologies.md:60` service list omits `nx-fcm` -> add `nx-fcm` (profile `push`, `deploy/docker-compose.yml:182`).

**B4. `prompt-orchestrate` skill (owner's standing decisions, replace the old rules)**
44. `.agents/skills/prompt-orchestrate/SKILL.md:7-10` description ("lightweight executor", "at most 2 rounds", "incremental diff in round 2") -> "Sonnet executor", "one review round per PR", the orchestrator merges when the gates below hold.
45. `:23` "Workers run on a fast model ... `model: "haiku"`" -> "Workers run on Sonnet: every `create_session` call passes `model: "sonnet"` for executors and reviewers; never Haiku."
46. `:26` "Two-round review cap" -> "One review round: exactly one reviewer session per PR reviewing `origin/master...<PR head sha>`. If it returns `REVIEW-VERDICT: changes`, the same executor pushes a fix (no second review); you check the fix against the review comments yourself."
47. `:28` "Never merge" -> "Orchestrator merges: you merge the PR yourself (`gh pr merge --squash`, mark ready first) only when ALL hold: the single review passed, or its fix commits are pushed; CI is green with `Passed!` for every test project and every required job above; the PR is mergeable; no open `blocked` issue exists for the prompt; and the PR changes only the prompt's declared paths (`gh pr diff --name-only`). Otherwise leave it open and report why."
48. `:36` "at most 4 concurrent executors" -> "No cap on concurrent executor/reviewer sessions; run as many as are ready, as long as their `Declared paths` and the shared files listed in `:35` do not conflict."
49. `:37,39` `model: "haiku"` -> `model: "sonnet"`.
50. `:39-43` steps 6-7 (Review Round 1/Round 2) -> single review round per item 46; `:45` step 9 "mark the PR ready for review" -> "merge per item 47, then archive worker sessions and unsubscribe from PR activity"; `:46` report: "review verdict" instead of "review rounds & verdict", add "merge commit".
51. `:52,54` prohibitions "Do not run more than 2 review rounds ..." and "Do not merge any PR or bypass `review-gates`" -> "Do not start a second review round" and "Do not merge unless every condition in item 47 holds; never bypass `review-gates`".
52. `.agents/skills/prompt-orchestrate/reference/session-prompts.md:3` ("lightweight worker model (`model: "haiku"`)") -> `model: "sonnet"`; `:23` ("Do not merge") in the Executor template stays (executors never merge; only the orchestrator does) and gets the clarification "the orchestrator merges, not you"; `:33` Reviewer header "Round <1|2> of at most 2" -> "the only review round for this PR"; `:37-38` delete the Round 2 range bullet and keep Round 1; `:53` Fix template "Review round <1|2>" -> "Review"; add to the Fix template "Your fix will not get a second review, so verify each fix locally against the cited comment and `Declared paths` before pushing."
53. `.agents/skills/prompt-author/SKILL.md:13` ("`prompt-orchestrate` dispatches Haiku executors") -> "dispatches Sonnet executors".

**B5. Skills that name the stale CI/solution layout**
54. `.agents/skills/prompt-execute/SKILL.md`: **checked, no stale statement found** (it opens a draft PR and never merges, still correct). Leave unchanged.

### C. Suspected (NOT in scope; do not edit, list in the PR description as follow-ups)

- Suspected: `.agents/skills/chat-domain/reference/parity-and-lessons.md` is a parity checklist against an "existing Tenant Registry chat" (a legacy system); `AGENTS.md` says never to reference legacy systems. Whether to delete the whole file or reword it is an owner decision. Check: `git grep -n "Tenant Registry" origin/master -- .agents/skills/chat-domain/reference/parity-and-lessons.md`.
- Suspected: `ui/Nx.UI.Components/Views/ChooseServerView.axaml.cs:9` and `contracts/Nx.Contracts.Identity/C2S/ProvisionMember.cs:29`, `server/Nx.Abstractions/Identity/ProvisionMemberCommand.cs:20` mention "Tenant Registry verification", "OIDC sign-in", "OIDC invite-only binding" in code comments. That is code; report only.
- Suspected: `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:75` still carries a `("Dapper.AOT", ["Nx.Infrastructure"])` package-ownership row. Code; report only.
- Suspected: `.agents/skills/omnichannel/reference/contract-names.md:7` still mentions `IOmnichannelStore`; prompt 52 edits that paragraph. After 52 merges, re-run `git grep -n "IOmnichannelStore" origin/master -- .agents`; if it remains, a follow-up prompt corrects it.
- Suspected: other prose in `deployment-topologies.md` (IdP client secrets in secrets list `:63-64`, `nx-config` volume, `proxy` service) may no longer match `deploy/docker-compose.yml` (which uses `cloudflared`, not `proxy`). Verify against compose before any edit; not touched here beyond items 25 and 43.
- Suspected: `docs/deploy/README.md:54` hedges about the old default key path ("chưa được xác minh (**Suspected**)"); leave as written.

## Tasks

Work file by file; after each file run the grep named in its item to confirm the stale text is gone. Do not add paragraphs: every edit shortens, deletes or reworded a sentence to the "required correction" above. Keep the language of each file (English for `AGENTS.md`, `README.md`, `ARCHITECTURE.md`, `SECURITY.md`, `CONTRIBUTING.md` and all `.agents/skills/**`; Vietnamese for `docs/deploy/**`). Never edit anything under `docs/execution/` except this prompt file.

1. **`AGENTS.md`** (items 33, 34 only). These two wording edits are the **only** changes; "Locked Architecture Decisions" text stays byte-identical. List both edits in the PR description so the reviewer can diff them.
2. **Dapper** (items 1-8): `chat-domain/SKILL.md`, `chat-domain/reference/schema.md`, `do-not-do/SKILL.md`, `testing/SKILL.md`, `ARCHITECTURE.md`.
3. **Root documents** (items 9-13, 35): `ARCHITECTURE.md`, `README.md`, `SECURITY.md`, `CONTRIBUTING.md`.
4. **nalix-core** (items 14-20).
5. **avalonia-client** (items 21-22).
6. **identity-and-deployment** (items 23-27, 43): edit `SKILL.md`, `deployment-topologies.md`, `sessions-provisioning-authz.md`, `vietnam-pdp-compliance.md`; `git rm` the two reference files in item 24; then `git grep -n -E "tenant-registry-contract|oidc-signin" -- .agents AGENTS.md docs ':!docs/execution'` must return nothing (remove every link to them).
7. **Remaining Tenant Registry / discovery strings** (items 28-32): `omnichannel/reference/facebook-messenger.md`, `review-gates/SKILL.md`, `testing/SKILL.md`, `testing/reference/isolation-and-permissions.md`, `chat-domain/*`, `csharp-aot/reference/build-and-packages.md`.
8. **Layout and CI** (items 36-40): `csharp-aot/reference/build-and-packages.md`, `testing/SKILL.md`, `review-gates/SKILL.md`.
9. **Deploy docs** (items 41-42): `docs/deploy/README.md`, `docs/deploy/packages.md` (edit only the listed lines; do not touch `docs/deploy/README.md:28-55`, the compose/role/key sections).
10. **Orchestrator skill** (items 44-53): `prompt-orchestrate/SKILL.md`, `prompt-orchestrate/reference/session-prompts.md`, `prompt-author/SKILL.md`.
11. **Final sweep.** Run the checks in Verification and fix anything left in a declared file. Anything left only in an undeclared file goes into the PR description under "Follow-ups", not into an edit.

## Constraints

- Corrections only (`do-not-do`, `review-gates` Gate 7): no new documentation, no new sections, no new rules other than the owner decisions in B4 items 44-52. Where a passage has no true replacement, delete it rather than inventing one.
- Do not change the meaning of any "Locked Architecture Decision" in `AGENTS.md`; do not change any Definition-of-done-style rule in the skills except where listed. The plausible wrong fix is to "modernize" skills by writing a new TOFU/identity design: the code under `client/Nx.Socket/Trust/` and `AGENTS.md:7,20` are the only sources of truth; copy their facts, nothing more.
- Vietnamese stays Vietnamese in `docs/deploy/**`; English stays English elsewhere. Preserve markdown tables and front-matter format of every skill (`name:`, `description:` keys).
- Do not edit history: `docs/execution/**` (other than this file) is the record of what was asked and must not be touched, even where it names `docker-compose.yml` at the root or `Dapper`.
- Do not edit `.agents/skills/omnichannel/reference/contract-names.md` (prompt 52) or `.agents/skills/chat-domain/reference/parity-and-lessons.md` (owner decision).
- `docs/deploy` consistency check for prompt 46 is read-only except items 41-42; do not rewrite the runtime-role, `NX_MIGRATE_ONLY` or host-key sections.
- No code, `.csproj`, `.props`, workflow or script changes. A required edit outside `Declared paths` is a `blocked` issue, not an ad-hoc change.
- Relevant skills: `do-not-do` (no legacy-system references), `review-gates` (Gate 7), `prompt-author`/`prompt-orchestrate` (the files being corrected; follow the new rules once merged, not before).

## Definition of done

- [ ] `git grep -n -i dapper -- AGENTS.md README.md ARCHITECTURE.md CONTRIBUTING.md SECURITY.md docs ':!docs/execution' .agents` prints exactly one line: `AGENTS.md:18` ("no Dapper").
- [ ] `git grep -n -i -E "tenant registry|tenant-registry|ITenantRegistry|\.well-known|nx-chat|OIDC|Entra|IOidc" -- AGENTS.md README.md ARCHITECTURE.md CONTRIBUTING.md SECURITY.md docs ':!docs/execution' .agents ':!.agents/skills/chat-domain/reference/parity-and-lessons.md'` prints only lines that are the `AGENTS.md:20` phrase "no external tenant registry, no OIDC".
- [ ] Files `.agents/skills/identity-and-deployment/reference/tenant-registry-contract.md` and `.../oidc-signin.md` no longer exist, and `git grep -n -E "tenant-registry-contract|oidc-signin" -- . ':!docs/execution'` returns nothing.
- [ ] `git grep -n -E "I?(Chat|Identity)Store|PostgresChatStore|PostgresIdentityStore|PostgresOmnichannelStore" -- AGENTS.md README.md ARCHITECTURE.md docs ':!docs/execution' .agents` returns nothing (`IOmnichannelStore` remains only in the undeclared `contract-names.md:7`).
- [ ] `git grep -n -i -E "haiku|at most 4 concurrent|two-round|Round 2|never merge|Do not merge any PR" -- .agents/skills/prompt-orchestrate .agents/skills/prompt-author` returns nothing; `prompt-orchestrate/SKILL.md` contains `model: "sonnet"`, the sentence "No cap on concurrent", the single-round rule, and the merge conditions: single review passed or fix pushed, CI green with `Passed!` for every test project, PR mergeable, no open `blocked` issue, only declared paths changed.
- [ ] `AGENTS.md:39` lists 11 test projects (`Nx.Architecture.Tests`, `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Sidecar.Tests`, `Nx.Connector.Zalo.Tests`, `Nx.FCM.Tests`, `Nx.Socket.Tests`, `Nx.Client.Sessions.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests`) and names `Nx.Server.TestDoubles`; `AGENTS.md:34` names `wasm/Nx.Web.slnx`.
- [ ] `review-gates/SKILL.md` names the checks `Build & Test (ubuntu-latest)`, `Build & Test (windows-latest)`, `Native AOT publish (...)` x5, `Mobile head (android)`, and says iOS is manual-dispatch only.
- [ ] `docs/deploy/README.md` and `docs/deploy/packages.md` state five images including `nx-fcm`; `git grep -n "chưa có\|4 image" -- docs/deploy` returns nothing.
- [ ] `git diff --name-only origin/master...HEAD` lists only files in `Declared paths` (plus the two deleted files); `git diff origin/master...HEAD -- AGENTS.md` shows exactly the two edits of items 33 and 34.
- [ ] The PR description lists: each `AGENTS.md` wording edit, the two deleted files, the Suspected/follow-up list from Findings C, and states that `docs/execution/**` and `contract-names.md` were not touched.

## Verification

Docs and skills only, so no build or test run is required (`review-gates` Gate 1, row "Docs, `.agents/skills/*`, ADRs only"). Run these checks from the repository root after the edits:

```pwsh
git grep -n -i dapper -- AGENTS.md README.md ARCHITECTURE.md CONTRIBUTING.md SECURITY.md docs ':!docs/execution' .agents
git grep -n -i -E "tenant registry|tenant-registry|ITenantRegistry|\.well-known|nx-chat|OIDC|Entra|IOidc" -- AGENTS.md README.md ARCHITECTURE.md CONTRIBUTING.md SECURITY.md docs ':!docs/execution' .agents ':!.agents/skills/chat-domain/reference/parity-and-lessons.md'
git grep -n -E "PostgresChatStore|PostgresIdentityStore|PostgresOmnichannelStore|IChatStore|IIdentityStore" -- . ':!docs/execution'
git grep -n -i -E "haiku|at most 4 concurrent|two-round|Round 2|never merge" -- .agents/skills/prompt-orchestrate .agents/skills/prompt-author
git grep -n -E "chưa có|4 image" -- docs/deploy
git diff --name-only origin/master...HEAD
git diff origin/master...HEAD -- AGENTS.md
```

## Out of scope

- Any change to `docs/execution/**` other than this prompt file (executed prompts are history).
- `.agents/skills/omnichannel/reference/contract-names.md` (prompt 52 owns it; follow-up after 52 merges) and `.agents/skills/chat-domain/reference/parity-and-lessons.md` (owner decision on the legacy-system reference).
- Code comments, `LayerDependencyTests.cs:75`, csproj, props, workflows, scripts, SQL (see Findings C).
- Rewriting `docs/deploy` runtime-role, `NX_MIGRATE_ONLY` or host-identity-key sections (consistency check only; they are correct).
- Writing new documentation, new ADRs, or a replacement for the deleted Tenant Registry/OIDC reference files; new TOFU documentation beyond the sentences specified in B2.
