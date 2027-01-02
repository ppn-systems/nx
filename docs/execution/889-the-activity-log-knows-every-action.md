# 889 — The activity log has one table of actions and a label for every detail

> **Type:** refactor
> **Scope:** `wasm`
> **Depends on:** 837-843 and 879 merged. 888 runs at the same time in the app. 890 runs at the same time in `wasm/` and edits the commands of the screens, not the activity log.
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/AuditLog/**`, `wasm/Nx.Web/Pages/**/Audit*.razor` and the components only it uses
> - `wasm/Nx.Web/Resources/Strings.resx`, `Strings.en.resx`: keys of the activity log
> - `contracts/Nx.Contracts.Identity/Audit/AuditDetailKeys.cs`: only a comment, or a key a stored row has and the list lacks
> - `tests/wasm/Nx.Web.Tests/**`: tests of the activity log
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{admin-portal,identity-and-privacy}/**`

**Skills:** `admin-portal`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. An action that is added to the server has to be named in up to four lists of the portal, and a detail the portal does not know is shown to an administrator as a raw key.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. AuditDetail: 31 copies of the same stream-and-writer frame, and audit JSON also built by hand in six stores (SC-04)

**What is wrong.** server/Nx.Application/Identity/AuditDetail.cs (621 lines) is the most changed file of the area (11 commits since October). Each method opens a MemoryStream, a Utf8JsonWriter, an object, and decodes the buffer again; only 1 to 5 lines differ. It holds the details of identity, deals, polls, friends, files and staff records in one class in the Identity namespace, so every feature edits it. The rule 'no text, no names' is stated only there, yet audit JSON is also written by string in PostgresOrganizationUnitStore.cs:152 and 366, PostgresChannelAccountStore.cs:112 and 363, PostgresChannelAccountAuditStore.cs:58, PostgresAccessTokenAccountStore.cs:148 and PostgresEgressProxyStore.cs:367. The reader, wasm/Nx.Web.ViewModels/Screens/AuditLog/AuditDetail.cs:23-32, keeps a hand-made list of known keys: 'proxyId' (written by two stores) and 'via' (AuditDetail.cs:43) are missing there, so the portal treats them as unknown keys.

**Checked by a second reader.** True: 31 MemoryStream frames, hand-written JSON in Infrastructure, keys unknown to the portal. EX04 is the same subject with a more complete list of sites (also PasswordSignInFlow, ChannelAccountService, two room stores, PostgresInboxStore; both miss PostgresMessageMutationStore.cs:265). One task, this one leading.

**Do.** Only step 6; the server part is on master (prompt 879). The list of known keys of the portal reads `AuditDetailKeys` and no key is spelled in the portal a second time; the portal class becomes `AuditDetailReader`. Every key gets a label in both languages or stands in a short list of keys hidden on purpose, each with its reason. Missing today are at least `via`, `proxyId`, `afterRoomId`, `beforeSeq`, `limit`, `survivorId`, `mergedIds`, `conversationCount` and `warningVersion`; find the others by comparing the lists. An id is shown the way the page shows ids today.

**Mind.** The JSON of old rows stays as it is, so key texts must not change. The portal part waits until the redesign of the wasm pages is merged. Keep the allow-list character: no general object overload.

### 2. One table for audit actions instead of four lists (PT11)

**What is wrong.** Screens/AuditLog/AuditText.cs keeps KnownActions (about 90 entries, from about l.15) and, separately, s_security, s_access and s_data (l.112-170), each repeating the same AuditAction values, plus UnnamedSentenceKey with number ranges such as `>= TagCreated and <= QuickReplyDeleted`. An action missing from the category lists silently gets AuditCategory.None, and a value later placed inside such a range silently gets a sentence key. Values are looked up with Array.IndexOf.

**Checked by a second reader.** True: one action in up to three lists plus number ranges, and a missing mark is silent. EveryAuditAction_IsKnown already covers the first list only.

**Do.** Private static readonly array of (Action, Category, HasUnnamedSentence) in today's order; KnownActions stays public and is derived, CategoryOf and IsKnown read a dictionary built once. Write AuditCategory.None for actions without a mark, and add a test that compares the derived answers with the old lists in the same PR, then keeps only the count of None entries by name.

**Mind.** Low. Compare the derived lists with the present ones once before removing them.

### 3. Small faults of the activity log page (H5)

**What is wrong.** Pictures of the redesigned page (prompt 839): the column "Nhóm" stays empty for a sign-in and for some settings, because `AuditText` gives those actions no category. Every detail button of the table is named "Chi tiết" alone (`Audit.razor`), so somebody who hears the page cannot tell them apart. The text key `Audit_ClearAll` is used nowhere.

**Checked by a second reader.** Seen by the coordinator on the pictures and in the code.

**Do.** Give each action that a reader would look for under "Bảo mật", "Quyền" or "Dữ liệu" its category, and where none fits write one neutral word in the column instead of leaving it empty. Name each detail button with the act and its time (no name of a person that the row does not show). Remove the unused key in both languages.

**Mind.** A mark says what kind of act it was; it never says that an act was bad.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- A label says in plain words what a member of staff understands; no English word, abbreviation or field name in the Vietnamese text.
- The detail shows nothing more than the stored row holds, and no id is turned into a name by asking the server (D17).
- Old rows stay readable: a key or value the portal does not know is shown as today, never dropped silently and never an error.
- The order of the filter of actions stays.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test fails when a constant is added to `AuditDetailKeys` and has neither a label nor a place in the list of hidden keys
- [ ] A test fails when a value of `AuditAction` is missing in the table of actions
- [ ] The pull request lists the actions whose mark changed, before and after
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
