# 904 — The tests of the database share one set-up: identity

> **Type:** test
> **Scope:** `tests`
> **Depends on:** 898 and 899 merged. 901, 902 and 903 run at the same time; 903 may touch a test that names a permission. A later prompt moves the tests of customers, 905.
> **Declared paths:**
> - `tests/server/Nx.Server.TestDoubles/**`
> - `tests/server/Nx.Application.Tests/{Identity,Chat,Persistence,Push,Retention,Storage}/**`
> - `.agents/skills/{testing,postgres-and-tenancy}/**`

**Skills:** `testing`, `postgres-and-tenancy`, `identity-and-privacy`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. One changed column of a member means an edit in dozens of test files today.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One PostgreSQL test fixture instead of the same set-up written in about 95 test files (PT01)

**What is wrong.** tests/server/Nx.Server.TestDoubles/PostgresTestDatabase.cs offers only StartAsync, GetConnectionString, DatabaseName and DisposeAsync. 125 files name it. 95 test files under tests/server hold their own `CREATE USER nx_runtime`, 95 build the nx_runtime connection by hand and 107 call SqlMigrationRunner.MigrateAsync, although PostgresTestCluster.BuildTemplateAsync has already migrated the template and created the role. Example: AuditLogStoreIntegrationTests.cs, l.33-62. Counted by normalised method body: 57 identical 14-line DisposeAsync plus 23 of a second variant, 9 identical 31-line InitializeAsync, 95 private `ExecAsync(string sql` helpers (36 identical), about 25 scalar/count helpers. 24 private helpers that wait for a lock waiter (WaitForLockWaitersAsync, WaitForALockWaiterAsync, WaitForBlockedAsync and others) are spread over 22 files. In all, tests/server has 7,893 duplicate lines in method bodies of 6 lines or more that occur at least 3 times.

**Checked by a second reader.** True: the template is migrated and the role created in PostgresTestCluster.BuildTemplateAsync, and 95 files repeat it. An xunit base class does not fit: Nx.Server.TestDoubles has no xunit reference, and satellite test projects use it too. The field style of today is enough.

**Do.** Extend PostgresTestDatabase only: Admin and Runtime (lazy NpgsqlDataSource made with PostgresDataSourceFactory), ExecAsync, ScalarAsync<T>, CountAsync, WaitForLockWaitersAsync; DisposeAsync disposes the sources before the drop. Test classes keep IAsyncLifetime with two one-line methods. Files that test migrations or start with empty: true stay. Move folder by folder; prove by CI, since no Docker is here.

**Mind.** Some tests may rely on a small difference: pool size, a second database, a role without a tenant. Compare each variant before replacing it. These tests need Docker, so a cloud session cannot prove the change; CI must.

### 2. Shared seed helpers for organization, member, account, contact and conversation (PT02)

**What is wrong.** Raw `INSERT INTO member` stands in 50 test files (65 places), organization in 74 files, omni_contact in 26, omni_conversation in 22, omni_channel_account in 22. Private helpers in tests/server: about 70 SeedMemberAsync, 37 SeedOrganizationAsync, 26 SeedAccountAsync, 25 SeedMember, 14 SeedRoom, 13 SeedConversationAsync. 157 files call CreateProvisionedMemberAsync, and 111 of them build a MemberRecord with a password-hash literal. 44 files have a private `RequestContext Context(...)`, with 12 and 9 identical 24-line copies (for example Omnichannel/Customers/CustomerListServiceTests.cs:163).

**Checked by a second reader.** Counts confirmed: member inserted in 50 files, organization in 74, CreateProvisionedMemberAsync in 157. The names are free. The rule that a value that matters stays an explicit argument is necessary.

**Do.** Folder Seeding in Nx.Server.TestDoubles: PostgresSeed (static methods over an NpgsqlDataSource, usable with PostgresTestDatabase.Admin), TestMembers.Record and TestRequests.Context. Put it in with PT01, in the same PR per folder, so each file is touched once. Row level security tests name both organizations explicitly.

**Mind.** Defaults can hide what a test depends on. Values that matter to a test must stay explicit arguments. Two-organization isolation tests must still name both organizations.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Only the set-up changes. No assertion, no case and no value that a test is about changes; each test keeps its name. Show it: the list of test names of the project before and after is equal, and a script shows that no line with `Assert` was changed or lost, each exception named.
- A test of row-level security or of a role uses the connection of `nx_runtime` as it does now, never that of the owner. Name in the pull request how you made sure of it for every file moved: this is the one fault that would make a test of isolation pass for nothing.
- Values that matter to a test stay in the test as arguments.
- Files of `Omnichannel/` are not touched here.
- A PostgreSQL server in the container may be used to run the tests; CI runs them on PostgreSQL 18 and has the last word.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] Lines before and after, and the time of the job `Test (server)` before and after
- [ ] One isolation test per folder was seen to fail when row-level security is switched off for its table, taken back afterwards
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Whatever the declared paths do not name.
