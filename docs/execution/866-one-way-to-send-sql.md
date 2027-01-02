# 866 — Stores share one way to add a parameter and to read a list

> **Type:** refactor
> **Scope:** `postgres`
> **Depends on:** 852, 854, 855 and 858 merged or in flight: 852 edits `PostgresConnectorCommandStore`. 863, 864 and 865 run at the same time: 863 owns `PostgresStaffRecordStore`, 864 renames two SQL classes.
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/**`, except `Identity/PostgresStaffRecordStore*.cs`
> - `tests/server/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/postgres-and-tenancy/**`

**Skills:** `postgres-and-tenancy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Every new store begins by copying the same four private helpers, under a new name each time.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Every store writes its own Npgsql parameter, command and list-reading helpers (SE03)

**What is wrong.** Under server/Nx.Infrastructure/Persistence: `private static void Add(NpgsqlCommand|NpgsqlBatchCommand, object)` is defined 42 times in about 30 files. A private `Command(session, sql, ...)` is in 10 files (PostgresFileDeletionStore:408, PostgresAnnouncementStore:400, PostgresStaffFileStore:418, PostgresStaffRecordStore:515, PostgresRoomBoardStore:288, PostgresFollowUpStore:481, and others). A nullable uuid parameter has six names: Uuid (PostgresStaffFileStore:430), UuidParameter (PostgresDataSubjectRequestStore:319), AddNullable (PostgresQuickReplyStore:254), AddUuid (PostgresDealPipelineStore:501), AddKey (PostgresDealStageStore:374), Nullable (PostgresStaffRecordStore:527). ReadRowsAsync exists twice (PostgresStaffRecordStore:976, DataSubjects/DataSubjectRows.cs:16). About 117 of 287 reader blocks are the same read-all-rows loop.

**Checked by a second reader.** True: 41 private Add helpers with the same body, and ten private Command helpers. Rewriting 117 read loops in the same move makes a very wide diff of low value, and some loops use sequential or multi-result reads.

**Do.** Internal `NpgsqlCommandExtensions` in `server/Nx.Infrastructure/Persistence`: `AddValue(this NpgsqlCommand, object?)` and the same for `NpgsqlBatchCommand` (null becomes `DBNull` as today), `AddNullable<T>(value, NpgsqlDbType)`, `ReadListAsync(this NpgsqlCommand, Func<NpgsqlDataReader, T>, ct)`; and `OrganizationDbSession.CreateCommand(sql, params ReadOnlySpan<object?>)`. Delete the private `Add`, `Command`, nullable-uuid and `ReadRowsAsync` helpers in all stores except `PostgresStaffRecordStore`. Other read loops stay as they are. One commit for each area (Chat, Identity, Omnichannel, the rest).

**Mind.** Sync and async null reads differ slightly, and some loops read two result sets; leave those alone. Split by area so that reviews stay readable.

### 2. Row reads and deal-step moves are copied between sibling stores (SE15)

**What is wrong.** Chat/Rooms/PostgresRoomModerationStore.cs:337, 356 and PostgresRoomAdministrationStore.cs:484, 504 have the same room read and ReadMemberAsync. Omnichannel/Deals/PostgresDealPipelineStore.cs (about 455-485) and PostgresDealStageStore.cs (about 340-367) have the same OpenForWriteAsync and the same block that moves open deals and inserts their steps. ChatSessionQueries and DealSessionQueries already exist for shared queries inside a transaction.

**Checked by a second reader.** Small, in existing homes (ChatSessionQueries, DealSessionQueries), and it concerns locking. I did not compare every copied line.

**Do.** Move the two room reads to ChatSessionQueries and the open and move blocks to DealSessionQueries; delete the copies. As proposed. Compare the SQL and lock order of both copies first; where they differ, keep two methods with names that say the difference.

**Mind.** Low. Keep the FOR UPDATE order. The store integration tests need Docker.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- No SQL text changes, no parameter changes its value, its order or its database type, and every command still runs in the session of its organization (D9). Where a helper set a type explicitly, the new call sets the same one: a parameter without a type can make PostgreSQL choose another plan or refuse a null.
- Nothing under `AsSpan` or `params` may allocate per row in a loop that runs for every message.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The pull request lists each deleted helper with what replaced it and the type it sets, before and after
- [ ] The integration tests of every changed store ran: in CI, or here against a PostgreSQL you started
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
