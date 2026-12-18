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

Tests are the only proof that org isolation, the wire contract, and the push-privacy rules hold. A feature without the tests in the matrix below is not done (`review-gates`).

## Non-negotiables

- **Every bug fix ships with a regression test** that fails without the fix.
- **Every tenant-data query has a cross-org test.** Seed org A and org B, run as A, and assert that B's rows are invisible, cannot be mutated, and cannot be referenced by id.
  This applies to reads, writes, search, counts, and "by id" lookups. A guard test enforces it (see the isolation reference).
- **Every packet handler has permission tests**: allowed role succeeds, wrong role is denied, a user from another org is denied,
  and a deactivated user is denied. Test the refusal, not just the happy path, and make the refusal distinguishable from an empty result.
- **Wire contract is golden-tested.** Changing a field order, type, or opcode fails a golden test on purpose (see wire reference).
- **Push and log privacy are tested.** Every push payload builder has a test asserting it carries no message text, no attachment name, and no contact PII.
- **Deterministic.** Use no wall clock, no random ids, no fixed ports, no `Thread.Sleep`, no fixed `Task.Delay` waits, no order dependence, and no shared mutable state between tests.
- **No production data, no real external services.** Zalo, Facebook, FCM/APNs, Google/Entra, and Tenant Registry are faked at their interface.
  Real-service smoke tests are opt-in only (`[Trait("Category","External")]`) and never run in CI.

## Stack & decisions

| Choice | Decision | Why |
|:--|:--|:--|
| Framework | xUnit 2.9.x (`xunit` + `xunit.runner.visualstudio`) | Standard xUnit 2.9.x runner compatible with `Avalonia.Headless` + `Avalonia.Skia` |
| Assertions | `Xunit.Assert` only | FluentAssertions v8+ is commercial. One style per repo |
| Fakes | Hand-written fakes behind Nx interfaces first; NSubstitute for incidental collaborators | Fakes encode behavior (e.g. fake Tenant Registry failure modes) |
| Time | `Microsoft.Extensions.Time.Testing.FakeTimeProvider` injected as `TimeProvider` | Advance time explicitly |
| Ids | Inject an id generator. Tests use a sequential deterministic generator | Stable ordering and snapshots |
| DB | Testcontainers.PostgreSql, real schema via the real migrations | Exercise SQL, `unaccent`, indexes, constraints |
| Object storage | Testcontainers generic `chrislusf/seaweedfs:4.58` (`server -s3`, S3 API) | Exercise presign and expiry against a real S3 API |
| UI | `Avalonia.Headless` + `Avalonia.Skia` for headless view tests. ViewModels are plain unit tests | No display server in CI |

## Projects & naming

- Test projects live under `tests/`: `architecture/Nx.Architecture.Tests`, `contracts/Nx.Contracts.Tests`, `server/Nx.Application.Tests`, `server/Nx.Host.Tests`, `client/Nx.Socket.Tests`, and `app/Nx.UI.Tests`.
  Integration tests (needing Docker) are tagged `[Trait("Category","Integration")]` so the fast loop can filter them out.
- Test classes are `public sealed class <Subject>Tests`, with the namespace mirroring the folder and top-level classes in file-scoped namespaces.
- Method names follow `Method_State_Expectation`, three PascalCase segments with no `Should`/`Test` prefix and no `Async` suffix.
  Example: `SendMessage_ChannelInOtherOrg_ReturnsNotFound`.
- One behavior per test. Use Arrange/Act/Assert with blank lines between the parts and no comments restating the code.

## Integration fixtures

- **PostgreSQL**: one container per test assembly (`IAsyncLifetime` collection fixture). Each test runs in its own
  **fresh database cloned from a migrated template** (`CREATE DATABASE t_x TEMPLATE nx_template`), or in a transaction that is rolled back.
  Never truncate shared tables between parallel tests. The container image pins the same major version as production. TBD: the PG major version (17 or 18).
- **SeaweedFS**: one container per assembly, with a unique bucket per test. Assert that the bucket is private (anonymous GET → 403) and that presigned URLs expire.
  Integration tests start their own Testcontainers; `deploy/docker-compose.dev.yml` is for manual local runs only and tests must not depend on it.
- **In-process Nalix server**: build a real host with the real handlers via
  `NetworkApplication.CreateBuilder()` → `UseLogger(...)` → `MapTcp<TProtocol>().OnPort(port)` → `MapHandlers<TController>()` → `Build()` → `await ActivateAsync()`.
  Connect with the Nalix SDK `TcpSession` (pattern verified in Nalix integration tests; check signatures before copying).
  Use a free-port helper and never a constant port. Await `TaskCompletionSource` signals with bounded timeouts (e.g. `WaitAsync(TimeSpan.FromSeconds(10))`).
- Tests that touch process-wide state (Nalix `InstanceManager`/`ConfigurationManager`, static pools) join a named `[Collection]`
  defined as a constant (no string literals scattered around) and restore that state in `DisposeAsync`.

## Per-feature matrix (minimum)

| Feature touches… | Required tests |
|:--|:--|
| A new SQL statement | Unit test of its mapping if it is non-trivial, plus an integration test against PG, **plus a cross-org isolation test** |
| A new packet / opcode | Round-trip serialize/deserialize, golden wire entry, opcode uniqueness passes, handler permission set (4 cases) |
| Message send/edit/recall/react/pin | Happy path, non-member denied, other-org denied, fan-out reaches only members of the same org, idempotent retry does not duplicate |
| Read receipts / typing | Coalescing and throttling with `FakeTimeProvider`; never persisted per keystroke |
| Search | Vietnamese with and without diacritics (`"Nguyễn"` ↔ `"nguyen"`), other-org invisibility, private-channel invisibility to non-members |
| Files | Presign issued only to members; URL expiry; MIME and size limits; object key contains no user-supplied path segments |
| Push | Payload contains ids and counts only (no text); muted, DND, and online-elsewhere suppression |
| Auth / Tenant Registry | Each failure mode in the Tenant Registry contract (org not registered, account not registered, Tenant Registry unavailable → defined behavior, cache hit/expiry) |
| Server discovery | An unlisted or unactivated server is rejected; a key-pin mismatch is rejected |
| Omnichannel | Inbound dedup by external message id; assignment round-robin/load-based distribution; no outbound send without an agent action; Zalo+FB identity merge; FB webhook HMAC reject |
| Oversee / audited read | Read-only enforcement (writes denied) and an audit row written per read |
| ViewModel | Command enablement, state transitions, error mapping. Headless view test only when there is layout or interaction logic (IME composition, virtualization) |

## Anti-patterns

- Asserting `count > 0` where an exact expected set is knowable. Assert the exact ids.
- Mocking Npgsql or Dapper. Integration-test the SQL instead.
- One giant end-to-end test per feature in place of the matrix rows.
- `[Fact(Skip = "...")]` without an issue link and an owner.
- Integration tests that pass only because org B was never seeded.

## Detail reference — load when needed

| Topic | File |
|:--|:--|
| Tenant-isolation guard test, SQL catalog scan, permission test template | [reference/isolation-and-permissions.md](reference/isolation-and-permissions.md) |
| Opcode uniqueness, wire golden file, protocol compat, push-payload privacy test | [reference/wire-and-privacy.md](reference/wire-and-privacy.md) |
