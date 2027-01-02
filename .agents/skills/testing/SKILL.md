---
name: testing
description: >-
  How to write and run tests in Nx: which test project covers which code, what
  runs without Docker, PostgreSQL and host fixtures, what a test must prove,
  the two-organization and permission cases, rules for guard and architecture
  tests, and what to do before deleting or weakening a test. Use when adding,
  changing, deleting or debugging a test, when deciding which tests a change
  needs, or when a test is flaky.
---

# Testing

Commands and the no-Docker filter are in `AGENTS.md`. xUnit with `Xunit.Assert` only. Fakes are hand-written doubles from `tests/server/Nx.Server.TestDoubles` and `tests/satellites/Nx.Satellites.TestDoubles` first; NSubstitute for incidental collaborators; a client session is substituted with `TestSessions.Substitute()` in `tests/app/Nx.UI.Tests`, which answers as an open, connected session does.

## Which project

| Code | Test project | Docker |
|:--|:--|:--|
| `contracts/` | `tests/contracts/Nx.Contracts.Tests` | no |
| `server/Nx.Domain`, `Abstractions`, `Application`, `Infrastructure` | `tests/server/Nx.Application.Tests` | for `Category=Integration` |
| `server/Nx.Handlers`, `Nx.Host` | `tests/server/Nx.Host.Tests` | for `Category=Integration` |
| each project under `satellites/` | the project of the same name under `tests/satellites/` | Sidecar, both connectors and Media for `Category=Integration` |
| `socket/` | `tests/socket/Nx.Socket.Tests`, `Nx.Socket.Sessions.Tests` | no |
| `ui/`, `app/Nx.Shell` | `tests/app/Nx.UI.Tests` (headless; rules in `avalonia-client`) | no |
| `wasm/` | `tests/wasm/Nx.Web.Tests` | no |
| structure, naming, deploy files, docs spelling | `tests/architecture/Nx.Architecture.Tests` | no |
| `deploy/*.sh` | `bash deploy/remote-deploy.test.sh`, `bash deploy/resolve-features.test.sh`, `bash tests/deploy/run.sh` | no |

There is no test project for `Nx.Domain` or `Nx.Infrastructure` on their own, and none for the platform heads. Building `Nx.Architecture.Tests` compiles nearly every production project, which makes it a cheap whole-tree compile check.

Without Docker, an existing PostgreSQL 18 can stand in for most database tests: set `NX_TEST_POSTGRES_ADMIN_CONNECTION` to a superuser connection string. It does not cover the tests that own a container.

## What a test must prove

- **It fails without the change.** Revert or break the production code once and watch the test fail; a test that passes on the old code proves nothing. This was the most common review finding after ordinary bugs. For a bug fix the regression test is mandatory.
- **It asserts behaviour or a rule over the whole tree.** Never the text of one named source file, never a line count, a method count or another pin that every routine change must edit. The one exception is behaviour that cannot be observed; then the test says why in a comment.
- **It asserts exact values**: the ids that must and must not be visible, the exact status. Not "count greater than zero". A refusal must be distinguishable from an empty result.
- **It is deterministic.** Time from `FakeTimeProvider`; wait on a signal with a bounded timeout, never a bare sleep; for "nothing arrives" use a positive control, a later message that must arrive first. No fixed ports, no dependence on test order, no real external service.
- **It runs beside any other class.** CI deals the classes of a project to several processes by measured seconds, so which classes share a process changes. A fixed file or port outside the temporary and Nalix folders the process was given breaks that.
- **It uses synthetic data.** No real phone number, name, token or customer content.
- **A headless test opens and shows a view model in one dispatch.** The next dispatch has a new dispatcher, so what the first still has to deliver never arrives; no pool thread reads `Dispatcher.UIThread`.

## Keep the suite small

No test enforces these; the suite grows without them.

- Before adding a test, name the production fault it catches and look for the test that already fails for it.
- Test each branch at the lowest layer that decides it; a facade or handler gets one test per wiring.
- Inputs that take the same branch are one theory row, plus the boundary that an off-by-one would move.
- Extend a test, or add a row, before copying its set-up.
- Do not test a double, a constant or the test's own set-up. What the store decides is asserted on PostgreSQL.

## Required cases

- A query over tenant data: seed organization A and B, act as A, and assert that B's rows cannot be read, changed or referenced by id. Remember that the fixture connects as a superuser (see `postgres-and-tenancy`).
- A handler: the allowed role succeeds; a wrong role is denied; a member of another organization is denied; a deactivated member is denied.
- A payload that leaves the server for push, a log line or an audit row: put a recognisable sentinel string into the message text, name or phone number and assert it is absent from the output.
- A wire change: the tests listed in `wire-and-handlers`.

## Fixtures

- PostgreSQL: use `PostgresTestDatabase`, one cloned database per test on a cluster shared by the process. A clone is migrated and has the `nx_runtime` login, so a test class adds no set-up for either: the code under test gets `Runtime`, seeding and reading back use `Admin`, `ExecAsync`, `ScalarAsync` and `CountAsync`, and `WaitForLockWaitersAsync` waits for a blocked statement.
- Plain rows, member records and request contexts come from `Nx.Server.TestDoubles/Seeding` (`PostgresSeed`, `TestMembers`, `TestRequests`). A value the test is about stays an argument in the test. Do not start a container per test or per class. Connections to the template or maintenance database turn pooling off. A query against a cluster-wide view filters by the current database. Never drop or truncate shared objects. Only tests that need cluster-level state own a container.
- Container images are pinned to the tags production uses in `deploy/docker-compose.yml`; change both together. Tests never depend on the development compose file.
- In-process host: copy `WireHelloWebSocketIntegrationTests` in `tests/server/Nx.Host.Tests`. Such classes share the collection `NxHostWebSocket`, because Nalix keeps process-wide state, and bind to a free port.
- A store interface has an in-memory double; a new method needs it.

## Reading files of the repository

A test reads a file only of what its project references, links or declares, and finds it with `RepositoryFiles.PathOf("server/Nx.Host")` (link `tests/contracts/Nx.Contracts.Tests/RepositoryFiles.cs`; it throws for any other path). For anything else add `<ReadsAtRunTime Include="..\..\..\deploy\backup\" />` to the project file. CI runs a project's tests only for changes of what it reaches (`scripts/ci-select.py`, see `deploy-and-ci`), so never find the root by hand. `Nx.Architecture.Tests` reads everything with `RepositoryLayout` and runs for every change but of documentation; a new folder outside all projects that it reads is declared in its project file, or its changes run everything.

## Guard tests

A guard in `Nx.Architecture.Tests` protects a standing rule for the whole tree. Before you delete or loosen a guard or any other test:

1. Name the rule it protects.
2. If the rule still stands, the replacement must be shown to fail when the production code breaks the rule.
3. Never delete a test because it fails or is inconvenient. If in doubt, keep it and raise it.

A guard that scans source must prove it scans something: include a case that shows it finds a violation. An allow-list entry carries a written reason and the list does not grow silently.

## Adding a test project

It must be added to CI in three places (a Linux shard, a Windows job, `tests/Nx.Tests.slnx`), or `CiTestShardTests` fails; see `deploy-and-ci`, which also says how CI runs a project in parts.
