---
name: postgres-and-tenancy
description: >-
  How Nx reads and writes PostgreSQL and keeps organizations apart: where SQL
  lives, the tenant session and row-level security, how to add a migration and
  the test files pinned to the migration set, the runtime database role, store
  doubles. Use when adding or changing SQL, a store, a table, an index or a
  migration under server/Nx.Infrastructure, or when a tenant-isolation, schema
  snapshot, migration or SQL smoke test fails. Not for wire packets.
---

# PostgreSQL and tenant isolation

Owner decisions that apply: D7 (Npgsql, hand-written SQL and readers, no ORM), D9 (organization isolation, fail-closed).

Isolation has three layers, and a change must keep all three: the `organization_id` predicate in every statement, forced row-level security on every tenant table, and a runtime database role that cannot bypass it.

## Writing SQL

- SQL lives only as `const string` fields of static classes whose name ends in `Sql`, in `server/Nx.Infrastructure/Persistence/<Area>/`. Parameters are positional (`$1`, `$2`). Enum values come from `SqlEnumValues`, never bare integers. No concatenation or interpolation of input.
- A statement is built with `OrganizationDbSession.CreateCommand(sql, values...)` and filled with `AddValue`, or with `AddNullable(value, NpgsqlDbType)` where PostgreSQL must know the type of a null; a plain read of every row is `ReadListAsync` (`NpgsqlCommandExtensions`). A store writes no helper of its own for these.
- A `LISTEN/NOTIFY` channel is a member of `NotificationChannels` (`server/Nx.Infrastructure/Persistence`): listeners use the member, `const` SQL interpolates it, and a migration script writes its value as a literal (`NotificationChannelGuardTests`).
- One `*Sql` class per store, or per small group of stores that share statements. A column list that several of those classes select lives once in a class whose name does not end in `Sql` (`Chat/ChatSqlColumns`), in a file named `*Sql*.cs` so the enum lint still reads it.
- This placement is what makes the guards see a statement: `SqlTenantIsolationGuardTests` (it must mention `organization_id`), the prepare smoke test (`SqlSmokeCatalog`; add an entry to its explicit parameter types when PostgreSQL cannot infer one) and the enum lint. SQL written anywhere else escapes all three without any failure.
- A statement that rightly has no `organization_id` (the `organization` table itself, a lookup before sign-in, a sweep that lists organizations) gets an entry with a written reason in the allow-lists of `SqlTenantIsolationGuardTests`. Some statement families may never be allow-listed; the test says which.
- Every tenant store call runs inside `OrganizationDbSession`, which pins the organization for row-level security until the transaction ends: an explicit transaction, or with `OpenReadAsync`, for a read that is one batch, the implicit one of that batch, which commits by itself, so such a batch must only read (no test enforces this). The organization id comes from the authenticated `RequestContext`, never from a packet field.
- Background work that covers many organizations lists their ids through `IOrganizationDirectory`, the one allow-listed statement for it, and then opens one tenant session per organization. It never runs one statement across organizations.
- Page by key or sequence, never by `OFFSET`. One exception: the numbered lists of the portal, through `PageWindow`, inside the first 10,000 rows (`chat-rules` keeps its own rule for messages). Their total is counted with the same conditions as their rows, never a shorter set, and never with `count(*) OVER ()`. Readers are hand-written over `NpgsqlDataReader`.

## The trap in tests

Integration tests connect as a superuser, and a superuser bypasses row-level security. A missing predicate, a missing policy or a missing grant therefore passes an ordinary integration test and fails in production. To prove isolation, either seed two organizations and assert on exact ids as organization A, or connect as the `nx_runtime` login that `PostgresTestCluster` creates.

## Adding a migration

1. New file `server/Nx.Infrastructure/Migrations/Scripts/NNNN_<slug>.sql`: four digits, the highest number in the folder plus one (do not fill old gaps), two-line header as in `csharp-conventions` (a script already on `master` keeps the header it was committed with). It is embedded and applied in name order, one transaction per script. When several prompts run in parallel, the number is assigned by the coordinator.
2. Never edit a script that is already on `master`: the runner stores a checksum and refuses a changed script at startup.
3. Write it idempotently (`IF NOT EXISTS`, `DROP POLICY IF EXISTS`).
4. A new tenant table needs, in the same script: `organization_id uuid NOT NULL` inside the primary key and every foreign key; `ENABLE` and `FORCE ROW LEVEL SECURITY`; the policy `nx_<table>_organization_isolation` in the same form as the newest script that creates a table; and `GRANT SELECT, INSERT, UPDATE, DELETE ON <table> TO nx_app` (append-only tables get `SELECT, INSERT` only). A forgotten grant works in superuser tests and fails in production.
5. No data changes on row-level-security tables inside a migration: migrations run as the owner, who has no tenant setting. Look at how existing scripts use a `SECURITY DEFINER` function when a backfill is unavoidable.
6. No `BEGIN`, `COMMIT` or `ROLLBACK` statement: the runner runs each script in one transaction (`MigrationTransactionGuardTests`).
7. A deploy migrates while the previous release still serves, so a script must work with that release: do not drop, rename or tighten what it still reads or writes; remove it one release after the code stopped using it. Never drop or rename a NOT NULL constraint by name, because its name differs between servers; use `ALTER COLUMN ... DROP NOT NULL`.
8. Enums are `smallint` with C# enums; times are `timestamptz` in UTC; keep tombstone columns instead of deleting rows that ordering or audit depends on.

These files in `tests/server/Nx.Application.Tests` are pinned to the migration set and change with every migration. Declare them in the prompt:

| File | What to change |
|:--|:--|
| `Persistence/Migrations/BaselineSchemaMigrationTests.cs` | the list of embedded script names |
| `Snapshots/schema-catalog.txt` | replace with the text the failing `SchemaCatalogSnapshotTests` prints between its BEGIN and END markers (needs Docker; without it, say so and let CI print it) |

The other migration tests read the set and the tenant tables from the assembly and the database. A new tenant table needs its policy, or `OrganizationRenameMigrationIntegrationTests` counts one policy too few.

## How migrations reach a database

In production and staging the Host image runs once as the database owner in migrate-only mode; the Host and every satellite then run as `nx_runtime`, a member of the `nx_app` role that holds the table grants, with auto-migration off. `PostgresRuntimeRoleGuard` stops a process that finds itself with a privileged role outside Development. Only Development auto-migrates as a superuser. Backups connect as the owner because the runtime role cannot dump forced-RLS tables.

## Stores

- Each `I*Store` in `server/Nx.Abstractions` has a PostgreSQL implementation and an in-memory double in `tests/server/Nx.Server.TestDoubles`. A new store method needs both, or service tests stop compiling.
- Every store-interface method needs a production caller (`StoreInterfaceCallerGuardTests`).
- The host builds each store class once, in `server/Nx.Host/Composition/PostgresStores.cs` or one of its bundles (`OmnichannelStores`, `ChatStores`, `PostgresIdentityStores`, ...), and passes that instance on; `PostgresHostStoreOwnershipTests` (no Docker) fails on a second construction.
- Npgsql is referenced only by `Nx.Infrastructure`. Connectors use the stores from there; they do not write their own SQL elsewhere.
- Commit first, then publish realtime events; never notify from inside a store.
- A table that holds personal data also needs export, erasure and retention coverage, and a row in the register that `PersonalDataCoverageTests` reads: see `identity-and-privacy`.
