---
name: testing
description: >-
  Use when writing, changing, or reviewing Nx tests, or deciding what a feature
  must be tested with — xUnit 2.9.x conventions, unit vs integration split,
  Testcontainers PostgreSQL/SeaweedFS, in-process Nalix server tests, Avalonia
  headless UI tests, opcode uniqueness and wire-compat golden tests, mandatory
  per-query organization-isolation tests, permission tests, deterministic
  time/ids, and the per-feature test matrix.
---

# Testing

Tests are the only proof that organization isolation, the wire contract, and the push-privacy rules hold. A feature without the tests in the matrix below is not done (`review-gates`).

## Non-negotiables

- **Every bug fix ships with a regression test** that fails without the fix.
- **A test fails because behaviour or a tree-wide rule broke, never because one file is written differently.** Source-text assertions on a single named file are not accepted.
- **Every tenant-data query has a cross-organization test.** Seed organization A and organization B, run as A, and assert that B's rows are invisible, cannot be mutated, and cannot be referenced by id.
  This applies to reads, writes, search, counts, and "by id" lookups. A guard test enforces it (see the isolation reference).
- **Every packet handler has permission tests**: allowed role succeeds, wrong role is denied, a user from another organization is denied,
  and a deactivated user is denied. Test the refusal, not just the happy path, and make the refusal distinguishable from an empty result.
- **Wire contract is golden-tested.** Changing a field order, type, or opcode fails a golden test until the manifest is edited by hand in the same PR (see wire reference and the development-phase rule in `nalix-core/reference/packets-and-opcodes.md`).
- **Push and log privacy are tested.** Every push payload builder has a test asserting it carries no message text, no attachment name, and no contact PII.
- **Deterministic.** Use no wall clock, no random ids, no fixed ports, no `Thread.Sleep`, no fixed `Task.Delay` waits, no order dependence, and no shared mutable state between tests.
- **No production data, no real external services.** Zalo, Facebook, and FCM/APNs are faked at their interface.
  Real-service smoke tests are opt-in only (`[Trait("Category","External")]`) and never run in CI.

## Stack & decisions

| Choice | Decision | Why |
|:--|:--|:--|
| Framework | xUnit 2.9.x (`xunit` + `xunit.runner.visualstudio`) | Standard xUnit 2.9.x runner compatible with `Avalonia.Headless` + `Avalonia.Skia` |
| Assertions | `Xunit.Assert` only | FluentAssertions v8+ is commercial. One style per repo |
| Fakes | Hand-written fakes behind Nx interfaces first; NSubstitute for incidental collaborators | Fakes encode behavior |
| Time | `Microsoft.Extensions.Time.Testing.FakeTimeProvider` injected as `TimeProvider` | Advance time explicitly |
| Ids | Inject an id generator. Tests use a sequential deterministic generator | Stable ordering and snapshots |
| DB | Testcontainers.PostgreSql, real schema via the real migrations | Exercise SQL, `unaccent`, indexes, constraints |
| Object storage | Testcontainers generic `chrislusf/seaweedfs:4.58` (`server -s3`, S3 API) | Exercise presign and expiry against a real S3 API |
| UI | `Avalonia.Headless` + `Avalonia.Skia` for headless view tests. ViewModels are plain unit tests | No display server in CI |

## Projects & naming

- Test projects live under `tests/`: `architecture/Nx.Architecture.Tests`, `contracts/Nx.Contracts.Tests`, `server/Nx.{Application,Host}.Tests`, `server/Nx.Server.TestDoubles` and `satellites/Nx.Satellites.TestDoubles` (shared fakes, not test projects), `satellites/Nx.{Sidecar,Connector.Zalo,FCM}.Tests`, `socket/Nx.{Socket,Socket.Sessions}.Tests`, `app/Nx.UI.Tests`, and `wasm/Nx.Web.Tests`.
  Integration tests (needing Docker) are tagged `[Trait("Category","Integration")]` so the fast loop can filter them out.
- Test classes are `public sealed class <Subject>Tests`, with the namespace mirroring the folder and top-level classes in file-scoped namespaces.
- Method names follow `Method_State_Expectation`, three PascalCase segments with no `Should`/`Test` prefix and no `Async` suffix.
  Example: `SendMessage_ChannelInOtherOrganization_ReturnsNotFound`.
- One behavior per test. Use Arrange/Act/Assert with blank lines between the parts and no comments restating the code.

## Integration fixtures

- **PostgreSQL**: one container per test process via the static `PostgresTestCluster` in `tests/server/Nx.Server.TestDoubles`
  (xUnit 2.9.x has no assembly fixture and a collection fixture would serialise the classes). Migrations run once into a template database;
  every test case gets its own `PostgresTestDatabase` (`CREATE DATABASE ... TEMPLATE ...`, serialised clones, dropped on dispose);
  `new(empty: true)` is for tests that must migrate themselves (history, golden catalog, migrate-only, listener).
  Template/maintenance connections use `Pooling=false`. Docker missing fails loudly (`InvalidOperationException`), never skips;
  `NX_TEST_POSTGRES_ADMIN_CONNECTION` points the cluster at an existing server. Own-container exceptions: `PostgresRuntimeRoleGuard*`
  (cluster roles) and `SendPathHarness.StartAsync(withStatements: true)` (`pg_stat_statements`). Scope `pg_stat_activity` probes with
  `datname = current_database()`. Never truncate shared tables between parallel tests. The image pins the same major version as production (17).
- **SeaweedFS**: one container per assembly, with a unique bucket per test. Assert that the bucket is private (anonymous GET → 403) and that presigned URLs expire.
  Integration tests start their own Testcontainers; `deploy/docker-compose.dev.yml` is for manual local runs only and tests must not depend on it.
- **In-process Nalix server**: build the real host with `Startup.BuildHost(options, logger, configureExtraHandlers: ...)` using `HostOptions { WebSocketHost, WebSocketPort, WebSocketPath = "/ws/", CertificatePath (temp dir), MaxConnections }`, then `await runtime.Application.ActivateAsync(...)`; connect with the Nalix SDK `WebSocketSession` (pattern: `tests/server/Nx.Host.Tests/WireHelloWebSocketIntegrationTests.cs`). Nx has no TCP transport.
  Use a free-port helper and never a constant port. Await `TaskCompletionSource` signals with bounded timeouts (e.g. `WaitAsync(TimeSpan.FromSeconds(10))`).
- Tests that touch process-wide state (Nalix `InstanceManager`/`ConfigurationManager`, static pools) join a named `[Collection]`
  defined as a constant (no string literals scattered around) and restore that state in `DisposeAsync`.

## Per-feature matrix (minimum)

| Feature touches… | Required tests |
|:--|:--|
| A new SQL statement | Unit test of its mapping if it is non-trivial, plus an integration test against PG, **plus a cross-organization isolation test** |
| A new packet / opcode | Round-trip serialize/deserialize, golden wire entry, opcode uniqueness passes, handler permission set (4 cases) |
| Message send/edit/recall/react/pin | Happy path, non-member denied, other-organization denied, fan-out reaches only members of the same organization, idempotent retry does not duplicate |
| Read receipts / typing | Coalescing and throttling with `FakeTimeProvider`; never persisted per keystroke |
| Search | Vietnamese with and without diacritics (`"Nguyễn"` ↔ `"nguyen"`), other-organization invisibility, private-channel invisibility to non-members |
| Files | Presign issued only to members; URL expiry; MIME and size limits; object key contains no user-supplied path segments |
| Push | Payload contains ids and counts only (no text); muted, DND, and online-elsewhere suppression |
| Auth | wrong password and unknown organization/email take the same path (constant-time dummy verification), deactivated member denied, session rotation and revoked-token reuse |
| Server key pinning | A key-pin mismatch (`HostKeyMismatch`) is rejected |
| Omnichannel | Inbound dedup by external message id; assignment round-robin/load-based distribution; no outbound send without an agent action; Zalo+FB identity merge; FB webhook HMAC reject |
| Oversee / audited read | Read-only enforcement (writes denied) and an audit row written per read |
| ViewModel | Command enablement, state transitions, error mapping. Headless view test only when there is layout or interaction logic (IME composition, virtualization) |

## Anti-patterns

- Asserting `count > 0` where an exact expected set is knowable. Assert the exact ids.
- Mocking Npgsql. Integration-test the SQL instead.
- One giant end-to-end test per feature in place of the matrix rows.
- `[Fact(Skip = "...")]` without an issue link and an owner.
- Integration tests that pass only because organization B was never seeded.

## Detail reference — load when needed

| Topic | File |
|:--|:--|
| Tenant-isolation guard test, SQL catalog scan, permission test template | [reference/isolation-and-permissions.md](reference/isolation-and-permissions.md) |
| Opcode uniqueness, wire golden file, protocol compat, push-payload privacy test | [reference/wire-and-privacy.md](reference/wire-and-privacy.md) |
