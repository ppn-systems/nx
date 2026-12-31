# 757 — Run the tests on PostgreSQL 18

> **Type:** test
> **Scope:** CI, test fixtures
> **Depends on:** none; 758 moves the servers and runs beside this one (it owns `deploy/` and `tests/deploy/`)
> **Declared paths:**
> - `.github/workflows/ci.yml`: only the image lists of the test shards
> - `tests/server/`, `tests/satellites/`, `tests/architecture/Nx.Architecture.Tests/`: only what names or depends on the major version
> - `scripts/android-emulator-signin.py`: the image
> - `.agents/skills/testing/SKILL.md`: the version

## Context

The owner decided on 2026-12-31 that Nx uses PostgreSQL 18. This prompt moves the tests; production stays on 17 until 758 and the owner's next deploy, so migrations and SQL must stay valid on 17 too.

## Findings

Read at 3a7c139d; look lines up again by name.

- `postgres:17-alpine` stands in `.github/workflows/ci.yml` (image lists of two shards), `tests/server/Nx.Server.TestDoubles/PostgresTestCluster.cs:32`, `tests/server/Nx.Application.Tests/ChatSendPathIntegrationTests.cs:78`, `PostgresRuntimeRoleGuardIntegrationTests.cs:24`, `tests/satellites/Nx.Connector.Zalo.Tests/PostgresFixture.cs:25`, `scripts/android-emulator-signin.py:379`. The number is also in a comment of `SqlPrepareSmokeIntegrationTests.cs:16` and in `.agents/skills/testing/SKILL.md:32`.
- The integration tests were run on 18.7 (Linux, not the Alpine image) at c2b8bae1: only two real failures, both because 18 stores NOT NULL as rows of `pg_constraint` (contype `n`): `SchemaCatalogDump.cs:35-37` and `OrganizationRenameMigrationIntegrationTests.cs:93`.
- `postgres:18-alpine` declares its volume at `/var/lib/postgresql`, no longer `/var/lib/postgresql/data`. Check every fixture that mounts or names a data directory (tmpfs too).

## Tasks

1. Use `postgres:18-alpine` in the places above.
2. Exclude contype `n` in the two places. Do not re-record the golden schema file for it: the snapshot must be equal on 17 and 18.
3. Leave migration scripts (checksummed) and `docs/execution/` alone.
4. If another test fails on 18, find out whether the test or the product is wrong. A product fault is a `blocked` issue with the evidence, not a changed test.

## Definition of done

- `git grep "postgres:17"` finds only files of `deploy/` and `tests/deploy/` and the guards of 758.
- All integration shards of CI are green on 18. The PR names the version the jobs really ran.
- `tests/architecture/Nx.Architecture.Tests` passes. A draft pull request with green `CI gate`.
