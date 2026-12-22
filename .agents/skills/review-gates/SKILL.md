---
name: review-gates
description: >-
  Use last, before committing, opening a PR, or reporting any Nx task as done —
  the definition of done and merge checklist: scoped build/test matrix with
  warnings-as-errors, Native AOT publish check, required tests, organization
  isolation and permission review, push/log privacy, sidecar endpoint
  allowlist, protocol version bump rules, docs/ADR updates, human-review
  matrix, and commit/branch conventions.
---

# Review gates

Invoke this skill after the implementation skills. Every gate either passes, or the PR states in plain words why it does not apply.
**Never claim a build, test, publish, or migration you did not run.** If the environment blocks it (no Docker, no SDK), say so, and let CI be the evidence.

## Gate 1 — Scoped build & test

| Touched | Local build | Local tests |
|:--|:--|:--|
| Docs, `.agents/skills/*`, ADRs only | none | none |
| One production project | `dotnet build <project>.csproj -c Release` (warnings = errors) | matching test project under `tests/` (`Nx.Architecture.Tests`, `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Sidecar.Tests`, `Nx.Connector.Zalo.Tests`, `Nx.FCM.Tests`, `Nx.Socket.Tests`, `Nx.Socket.Sessions.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests`; plus the CI matrix), plus integration tests for touched SQL or handlers |
| `Nx.Contracts.*` (packets, `*OpCode` bands) | consuming `.csproj` files (`Nx.Host`, `Nx.Sidecar`, `Nx.Connector.*`, `Nx.Socket`, etc. — no root `.slnx`) | `Nx.Contracts.Tests` (golden + opcode uniqueness) plus `Nx.Host.Tests` and `Nx.Socket.Tests` |
| `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig` | all `.csproj` targets in `Release` (no root `.slnx`) | the whole test suite |
| SQL migration | `Nx.Infrastructure` | integration suite against a fresh PG from zero (`SchemaCatalogSnapshotTests` golden updated in the same PR), plus an upgrade from the previous release schema once a release exists (N/A before the first deploy, say so in the PR body) |

- Zero errors, zero warnings, and `dotnet format --verify-no-changes` on touched projects.
- A local build alone does not make a PR mergeable; CI green is the gate: `CI gate` must succeed. It implies the test shards `Test (app)`, `Test (host)`, `Test (satellites)`, `Test (light)` and `Build & Test (windows-latest)` whenever `code` changed (anything other than docs/`.agents`/repo metadata), the five `Native AOT publish (...)` jobs whenever contracts/server/satellites or any project/props file changed (always on master), and `Mobile head (android)` whenever app/socket/ui/contracts or any project/props file changed (always on master).

## Gate 2 — Native AOT publish

Run this whenever `Nx.Host`, `Nx.Sidecar`, `Nx.Connector.*`, `Nx.Infrastructure`, `Nx.Contracts.*`, or a package version changes:

- `dotnet publish -c Release -r <rid>` of `Nx.Host` and `Nx.Sidecar` produces **no IL2xxx/IL3xxx/DAP warnings**, and the binary starts and answers a smoke check (WebSocket handshake or `GET /healthz`). CI runs `Native AOT publish (<project>)` for Nx.Host, Nx.Sidecar, Nx.Connector.Zalo, Nx.Connector.Messenger and Nx.FCM (`.github/workflows/ci.yml`, job `aot-publish`) and `Mobile head (android)` (job `mobile-heads`), gated by `Detect changes` and always run on master pushes; `Mobile head (ios)` runs only on manual dispatch.
- A new package went through the admission checklist (`csharp-aot` reference).
- Native mobile client heads that trim (`Nx.iOS`, `Nx.Android`) and `Nx.Desktop` (`PublishAot=true`) publish without new trim/AOT warnings. (The chat client has no Browser/WASM head; the admin portal under `wasm/` is Blazor WebAssembly.)

## Gate 3 — Tests present

The `testing` per-feature matrix rows for this change exist and pass. Every bug fix carries a regression test that fails without the fix.
Tests are deterministic: no fixed ports, no sleeps, injected time and ids.

## Gate 4 — Tenancy & permissions (security)

- Every new or changed SQL statement is tenant-scoped (`organization_id`) or has an allowlist entry with a reason. The guard test passes.
- Every new handler declares its permission (e.g. Nalix `[PacketPermission]`; verify the attribute semantics in Nalix source) **and** the service re-checks membership/role on the specific resource (defense in depth).
- No API accepts an `OrganizationId` from the client as authority. Organization comes from the authenticated session only.
- Cross-organization and permission tests exist (`testing` Layer 2/3).
- An oversee/audited read writes its audit row.

## Gate 5 — Privacy & data protection

- Push payloads contain ids and counts only. The sentinel test passes.
- Logs and metrics carry no message text, file names, contact PII, tokens, presigned URLs, or Zalo/Facebook credentials.
- Objects stay in private buckets. Presigned URLs have short expiry and are issued only after a membership check.
- New personal-data fields are listed in the data inventory with purpose, retention, and the deletion path (VN PDPL 91/2025 + Decree 356/2025). The compliance detail lives in `identity-and-deployment` (Vietnam PDP reference).
- Omnichannel never sends outbound to a customer without an explicit agent action, unless a designed feature (ADR) says otherwise.
- A new Zalo-personal feature (group chat, friend request, find-by-phone, pin/mute/labels sync) is agent-initiated, per-account capped, off by default where the omnichannel skill says so, and carries no phone number, member name or message text in logs, push or audit payloads.
- A new platform is a `ChannelCapabilitiesTable` row plus a connector on `Nx.Satellites.Runtime`; no `ChannelKind` branch outside the table.

## Gate 6 — Surface area

- **HTTP**: `Nx.Sidecar` exposes only (a) Facebook webhook verify and receive, (b) file presign for upload and download, and (c) `/healthz`. Server discovery/pinning uses direct Nalix WebSocket TOFU (`ServerProbeClient`) without HTTP.
- **Protocol**: apply the version rules below.

## Protocol version rules

`WireProtocol.Version` (`ushort` in `Nx.Contracts.Common`) is compared strictly for **exact equality (`==`)** in `C2S/WireHello` → `S2C/WireHelloReply` (never `>=` or `min..max` ranges). `WireHello` itself is frozen forever.

| Change | Classification | Required |
|:--|:--|:--|
| New packet + new opcode in its module `*OpCode` band | Development phase | Golden updated with its handlers/clients/tests; no `WireProtocol.Version` bump |
| Add, remove, rename, retype or renumber a field or packet | Development phase | Golden diff reviewed and updated with its handlers/clients/tests/docs in the same PR; no `WireProtocol.Version` bump (see `nalix-core/reference/packets-and-opcodes.md`) |
| Change handshake/crypto, edit `WireHello`/`WireHelloReply`/`MutationResult`; after the first public release, any shipped-shape change | **Breaking** | Avoid. If unavoidable: ADR, bump `WireProtocol.Version`, verify `WireHelloReply(VersionMismatch, RequiredVersion)` + disconnect test, `!` commit |
| Semantics change with the same bytes (e.g. meaning of a flag) | **Breaking** | Treat as breaking. Prefer adding a new field or opcode |

## Gate 7 — Docs & decisions

- An architectural change (new dependency, new endpoint, new storage, a tenancy or crypto change, a new external integration) needs an ADR merged first or in the same PR.
- The per-module `*OpCode` static classes (`IdentityOpCode`, `ChatOpCode`, `OmnichannelOpCode`, `StorageOpCode`, `SharedOpCode`) and protocol doc are updated with any packet change.
- A skill rule that turned out wrong gets fixed in the same PR, not later.
- Placeholder docs or code (`TODO: implement`) are never reported as done.

## Do NOT merge if

- Any gate above fails without a written N/A reason.
- A query lacks tenant scope, or a handler lacks a permission check.
- A push payload or log line can contain message text.
- A bucket or object is publicly readable, or a URL has no expiry.
- The golden wire diff was not reviewed and updated together with its handlers, clients and tests.
- A secret, token, cookie, or customer data is in the diff (including test fixtures and screenshots).
- The diff mentions or depends on any unrelated sibling product of the owner (see `do-not-do`).

## Human review required

| Change | Reviewer |
|:--|:--|
| Protocol/wire, handshake/crypto, opcode bands | Owner (Nalix maintainer) |
| Tenancy, permissions, auth, key pinning (TOFU) | Owner + security reviewer |
| Schema migration, retention/deletion | Owner |
| Omnichannel outbound behavior, Zalo.Net usage | Owner + product |
| New package, new HTTP route, stack change | Owner (ADR) |

## Commits & branches

- Never commit to `master`. Use a `<type>/<slug>` branch off a freshly fetched `origin/master` and a PR. Stage only the task's files (`git status --short` first).
- Conventional Commits: `feat` → minor, `fix` → patch, `!`/`BREAKING CHANGE:` → major. `docs`, `test`, `refactor`, `perf`, `ci`, and `chore` do not bump on their own.
- One concern per PR. Every commit compiles. The PR body lists what was built and tested, which gates were N/A, and why.
