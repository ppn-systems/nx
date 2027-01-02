# 863 — The list of people, the staff record and its reminders each get their own service and store

> **Type:** refactor
> **Scope:** `identity`
> **Depends on:** 854, 855 and 858 merged. 864, 865 and 866 run at the same time: 864 works in `server/Nx.Host/Composition` and the omnichannel handlers, 865 in the workers of the host, 866 in the SQL helpers of every other store. 834 works in the portal.
> **Declared paths:**
> - `server/Nx.Application/Identity/{StaffRecords,People}/**`, `server/Nx.Abstractions/Identity/{StaffRecords,People}/**`, `server/Nx.Abstractions/Persistence/Identity/**`, `server/Nx.Domain/Identity/{StaffRecords,People}/**`
> - `server/Nx.Infrastructure/Persistence/Identity/PostgresStaffRecordStore*.cs`, its SQL class and the new stores beside it
> - `server/Nx.Handlers/Identity/**`: the staff record handlers; `server/Nx.Host/**`: only the lines that build and hand over these services
> - `contracts/Nx.Contracts.Identity/{StaffRecords,People}/**`, and the golden files of `tests/contracts/**` if a name in them changes
> - `socket/**`, `wasm/**`, `ui/**`, `app/**`: only a `using` or the name of a moved type
> - `tests/**`: the tests of the moved types, and usings
> - `docs/pdp-compliance.md`: only the name of a class
> - `.agents/skills/{identity-and-privacy,postgres-and-tenancy,admin-portal}/**`

**Skills:** `identity-and-privacy`, `postgres-and-tenancy`, `wire-and-handlers`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. About 480 lines of rules on who may change what in a staff record can only be tested with a database today, and every change to the list of people goes through the class that holds the most private data of the product.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. StaffRecordService does four jobs: list of people, life of a record, edit decisions, reminders (SC-06)

**What is wrong.** server/Nx.Application/Identity/StaffRecords/StaffRecordService.cs (1081 lines) with .Reminders.cs (154). Jobs: (a) the list of people with and without accounts: ListPeopleAsync, AsksForTheAccountsAlone, AsksAboutRecords (lines 104-237), which works for callers without the staff node and uses member rights; (b) Get, Create, Ensure, GiveSignIn, Merge, Delete, Reveal, retention; (c) pure decisions without any store: Decide, DecideRecord, DecidePapers, DecidePayInsurance, DecideContract, DecidePay, DecideEvent, DecideYear, DecideDeleteRow, DecideRow, Personal, Work, Leaving, Changes, Merge, IsEmpty (about 480 lines); (d) reminders. IStaffRecordService has 14 methods, called from one handler class in two files. The class has no in-memory store double, so even the pure rules of (c) are reached only by integration tests that need Docker (StaffRecordServiceIntegrationTests, OneListOfPeopleIntegrationTests, PeoplePagingIntegrationTests, StaffReminderIntegrationTests). All 6 recent commits on it also touched PostgresStaffRecordStore.cs; 5 touched StaffRecords.cs, which packs 20 types.

**Checked by a second reader.** True: list of people, record life, about 480 lines of pure decisions and reminders in one class, and the decision rules are reached only through Docker tests. But the store should be split along the same lines, which SE12 proposes, and the contracts namespace People today holds only PeopleSort.

**Do.** One series together with SE12 and SA14(3). a) StaffRecordEditor (internal, all Decide*, Edit, Personal, Work, Leaving, Changes) and StaffRecordMerge, moved unchanged, with unit tests that need no Docker. This step first; it has most of the gain. b) IPeopleService/PeopleService for ListPeopleAsync over IPeopleStore. c) IStaffReminderService/StaffReminderService over IStaffReminderStore. d) StaffRecordService keeps the record life, retention, Ensure, GiveSignIn and Merge. e) Split Nx.Domain StaffRecords.cs by subject. Rights through StaffRecordAccess (SC-05).

**Mind.** The protected values compare by array instance in Changes(); move it unchanged. Logging category of StaffValueUnreadable and StaffRecordKeyMismatch may change with the class. The handler and Host composition get two more services.

### 2. PostgresStaffRecordStore does four jobs and picks its error mapping by the generic type (SE12)

**What is wrong.** server/Nx.Infrastructure/Persistence/Identity: PostgresStaffRecordStore.cs is 1030 lines plus a Reminders partial of 176. It reads and writes the record, lists people (records joined with accounts: ListPeople, CountPeople, ReadDepartments, ReadAccounts), links accounts (Ensure, GiveSignIn, Merge) and keeps reminders. InSessionAsync, near line 999, compares typeof(T) with typeof(OpStatus?) and casts through object to choose what a database error becomes.

**Checked by a second reader.** True: the typeof(T) branch with a cast through object is there, and the lists and reminders are separate from the write path. It belongs with SC-06. IPeopleDirectoryStore is longer than needed.

**Do.** In the series of SC-06: split IStaffRecordStore into IStaffRecordStore (record, account link, retention), IPeopleStore (lists and counts) and IStaffReminderStore. InSessionAsync gets a parameter Func<PostgresException, T?>, where null means rethrow as today; the two present mappings (taken email to Conflict; unique to Conflict and foreign key to NotFound) become named static functions given by the callers. Audit rows stay in the writing transaction.

**Mind.** Medium: audit rows must stay in the same transaction as the write. Only StaffRecordService calls the store.

### 3. Small contract names that do not follow their own area (SA14)

**What is wrong.** (1) The type is QuickReplyWire and the list packet ListQuickReplies, but the writes are UpsertQuickReplyTemplate and DeleteQuickReplyTemplate (0x4042, 0x4044). (2) ReactMessage (0x4064) stands beside SendChannelMessage and RecallChannelMessage and reads like the chat packet SetReaction. (3) The folder and namespace Nx.Contracts.Identity.People holds one file, PeopleSort, while ListPeople, PersonRowWire and PeopleSignInFilter, which use it, are in Nx.Contracts.Identity.StaffRecords.

**Checked by a second reader.** (1) is right. (2) is right in intent; the packet sets or clears a reaction (None clears), so a Set name fits, but it should name the message like its neighbours. (3) is the wrong direction: with SC-06 the list of people becomes its own feature, and a caller without the staff right uses it, so the namespace People should be filled, not removed.

**Do.** Only (3): move `ListPeople`, `ListPeopleReply`, `PersonRowWire` and `PeopleSignInFilter` to `Nx.Contracts.Identity.People` beside `PeopleSort`. Opcodes, layout and packet names stay. (1) and (2) are a later prompt.

**Mind.** Very low. Golden manifests change in names only. Do it together with SA12, so the manifests change once.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- This is the most private data of the product (D12, D17). No right is asked later, less often or of another caller than before, no value is decrypted for a caller who did not get it before, no audit row is lost, doubled or moved out of the transaction of its write. The pull request holds a table: each public method, the right it asks, what it reads before that, its audit rows, before and after.
- Order of the commits: first the rules moved unchanged with their unit tests, then people, reminders, stores, domain types, contracts. Each commit builds.
- SQL texts do not change, except that they may stand in another class. The tenant guard and the smoke catalog keep covering every statement.
- The comparison of protected values by array instance moves unchanged. Buffers with plain values are cleared where they are cleared today.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The rules of `StaffRecordEditor` and `StaffRecordMerge` have unit tests that run without Docker, among them: a change without the right, a reveal without the right, two records joined that both hold a value
- [ ] The table of rights, reads and audit rows is in the pull request
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
