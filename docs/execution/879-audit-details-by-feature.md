# 879 — The detail of an audit row is built in one way, by feature

> **Type:** refactor
> **Scope:** `audit`
> **Depends on:** 852 and 863 merged. 875 and 877 run at the same time in the host, 874 renames mappers, 843 changes the page of the audit log under `wasm/`, which this prompt leaves alone.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/Audit/**`: the constants of the keys
> - `server/Nx.Domain/Identity/Audit/**`, `server/Nx.Application/**`
> - `server/Nx.Infrastructure/Persistence/**`: only where a detail is written
> - `tests/server/**`, `tests/contracts/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{identity-and-privacy,postgres-and-tenancy,omnichannel}/**`

**Skills:** `identity-and-privacy`, `postgres-and-tenancy`, `omnichannel`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The rule that an audit row holds ids and no text stands in one class, and six stores and two services write their JSON past it.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. AuditDetail: 31 copies of the same stream-and-writer frame, and audit JSON also built by hand in six stores (SC-04)

**What is wrong.** server/Nx.Application/Identity/AuditDetail.cs (621 lines) is the most changed file of the area (11 commits since October). Each method opens a MemoryStream, a Utf8JsonWriter, an object, and decodes the buffer again; only 1 to 5 lines differ. It holds the details of identity, deals, polls, friends, files and staff records in one class in the Identity namespace, so every feature edits it. The rule 'no text, no names' is stated only there, yet audit JSON is also written by string in PostgresOrganizationUnitStore.cs:152 and 366, PostgresChannelAccountStore.cs:112 and 363, PostgresChannelAccountAuditStore.cs:58, PostgresAccessTokenAccountStore.cs:148 and PostgresEgressProxyStore.cs:367. The reader, wasm/Nx.Web.ViewModels/Screens/AuditLog/AuditDetail.cs:23-32, keeps a hand-made list of known keys: 'proxyId' (written by two stores) and 'via' (AuditDetail.cs:43) are missing there, so the portal treats them as unknown keys.

**Checked by a second reader.** True: 31 MemoryStream frames, hand-written JSON in Infrastructure, keys unknown to the portal. EX04 is the same subject with a more complete list of sites (also PasswordSignInFlow, ChannelAccountService, two room stores, PostgresInboxStore; both miss PostgresMessageMutationStore.cs:265). One task, this one leading.

**Do.** 1. Public static `AuditDetailJson.Write(Action<Utf8JsonWriter>)` in `server/Nx.Domain/Identity/Audit`. 2. The names of the keys as constants in `contracts/Nx.Contracts.Identity/Audit/AuditDetailKeys.cs`. 3. The builders that only services use are split by feature in Nx.Application, each an internal static class `<Feature>AuditDetail` beside its services: StaffRecord, File, Role, DataSubject, Channel, and what remains of `AuditDetail` for the rest. 4. A detail that is written inside a store gets a named method in `server/Nx.Domain/Identity/Audit/StoreAuditDetail`. 5. Convert every place that writes JSON by hand: those named above, `PasswordSignInFlow` (two places), `ChannelAccountService` if one is left after prompt 852, `PostgresRoomAdministrationStore` (two), `PostgresRoomOverseeStore`, `PostgresInboxStore`, `PostgresMessageMutationStore`, and any other you find. Where the detail is built inside an SQL text from values only the database has, leave it, use the same key names, and name it in the pull request. 6. A guard test: no string that holds JSON is given as the detail of an audit row under `server/`. The part about `wasm/` comes in a later prompt.

**Mind.** The JSON of old rows stays as it is, so key texts must not change. The portal part waits until the redesign of the wasm pages is merged. Keep the allow-list character: no general object overload.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Every detail keeps its keys, the order of its keys, its values and their kinds, byte for byte: first write a test table with the text of every detail as it is today, and keep it green through the change.
- No method takes an object, a dictionary or a free text: each names its values by their types, and a value is an id, a number, a date, an enum or a fixed word (D17).
- An audit row stays in the transaction it is in today.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The table test holds every builder and every detail a store writes
- [ ] The pull request lists the keys the portal does not know yet, for the later prompt
- [ ] A test fails when a constant of a key is written by no builder
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
