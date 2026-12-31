# 778 — Database connections do not compile short queries

> **Type:** perf
> **Scope:** server storage
> **Depends on:** none. 779, 780, 781, 782, 783, 784 run beside this one and share no file with it; 751, 762, 764, 765, 772, 774 and 777 are in flight
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/PostgresDataSourceFactory.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/CustomerBookSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresCustomerBookStore.cs`
> - `tests/server/Nx.Application.Tests/PostgresDataSourceFactoryTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `docs/deploy/README.md`
> - a new test class beside the named ones, if a new test fits none of them

Read the `postgres-and-tenancy`, `deploy-and-ci`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** server/Nx.Infrastructure/Persistence/PostgresDataSourceFactory.cs:37-55 (BuildConnectionString); the existing local workaround at Omnichannel/CustomerBookSql.cs:132, used in PostgresCustomerBookStore.cs:50 and :100
- **What:** JIT is on by default and nothing in deploy/ or the data source turns it off for the application. The customer book already works around it with an extra `set_config('jit','off',true)` statement. Measured on the same data, on and off: room sync for a member of 502 rooms 75-93 ms vs 14-16 ms; CRM totals of an agent with restricted visibility 544-771 ms vs 245-289 ms; first CRM page of the same agent 776-1044 ms (605-733 ms of it JIT) vs 225-252 ms; inbox counters 540-650 ms vs 390-567 ms. Queries of 1-10 ms never reach the JIT threshold and are not affected.
- **Checked by a second reader:** As proposed, in BuildConnectionString: append '-c jit=off' to Options unless the given Options already name jit, and keep any other options given. Prefer this to the role setting, because it covers the satellites, tests and self-hosted servers with another role name. docs/deploy/README.md documents a transaction-mode pooler as a possible setup, and such a pooler may refuse startup options, so add one line there on using ALTER ROLE instead. About -15/+10 of code, plus one or two tests and the README line. The section Change below decides where the two differ.

## Goal

no application connection spends time compiling short queries.

## Change

- `BuildConnectionString` adds `-c jit=off` to `Options`, unless the given options name `jit`. Other given options stay.
- Delete `CompileNoPlan`, its two uses, the skipped result sets and its allow-list entry.

**Trap.** a transaction-mode pooler may refuse startup options, and the server would then not connect at all.
  - Add no option when auto-prepare is 0. That is the setting the README already prescribes for poolers.
  - Say in the README to use `ALTER ROLE ... SET jit = off` there instead.

## Definition of done

- [ ] Measured before and after, in the PR: `EXPLAIN (ANALYZE, BUFFERS)` of room sync, the first CRM page and the CRM totals on a seeded PostgreSQL 18. Point the test fixture at it with `NX_TEST_POSTGRES_ADMIN_CONNECTION`. Room sync 75-93 to 14-16 ms (measured). First CRM page of a restricted agent 776-1044 to 225-252 ms (measured).
- [ ] These tests pass unchanged: CustomerBookStore, CustomerListStore, ChatSearchStore and the round-trip integration tests.
- [ ] New tests, each of which fails without the change: a factory connection reports `jit` off; an explicit option is kept; auto-prepare 0 adds no option.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
