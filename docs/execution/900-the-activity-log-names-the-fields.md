# 900 — The activity log names the fields that were changed

> **Type:** fix
> **Scope:** `wasm`
> **Depends on:** 889 and 893 merged. 894 (pages of the portal), 898 (names in the contracts) and 899 (permissions) run at the same time and add or change lines in the resource files and in `smoke.mjs`; keep both sides in a merge.
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/AuditLog/**`
> - `wasm/Nx.Web/Components/AuditSentence.razor`, `wasm/Nx.Web/Pages/Organization/Audit.razor`: only if the line of a detail is drawn there
> - `wasm/Nx.Web/Resources/Strings*.resx`: new keys
> - `wasm/Nx.Web/e2e/smoke.mjs`: the check of the activity log
> - `server/Nx.Application/Identity/StaffRecords/**`, `server/Nx.Application/Identity/Members/**`, `server/Nx.Domain/Identity/**`, `contracts/Nx.Contracts.Identity/Audit/**`: only the constants or the list of names that the guard needs; no stored value changes
> - `tests/wasm/Nx.Web.Tests/**`, `tests/server/Nx.Application.Tests/Identity/**`, `tests/architecture/Nx.Architecture.Tests/**`: the tests of this prompt
> - `.agents/skills/{admin-portal,identity-and-privacy}/**`

**Skills:** `admin-portal`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

An entry of the activity log that says what was changed on a person lists the fields by their stored names: an administrator who reads Vietnamese sees "Trường đã đổi: birthDate, account". Prompt 889 gave every key of a detail a word in both languages and left the values of `fields` as a follow-up. About 30 names can stand there; they come from `AuditDetail.MemberFields`, `StaffRecordAuditDetail.StaffFieldsChanged`, and the writer of a changed file, and from every other caller of `AuditDetailKeys.Fields` in `server/`. Paging through the rooms that are read under supervision writes `afterRoomId`, which is empty on the first page and is shown as "null".

## Work

1. **Names of fields.** Find every name that server code can write under `fields`, by reading each caller, not by guessing. Give each a word in both languages, the same word the form of the person uses for that field: look up the label there and reuse its key where there is one, so that one field does not get two names. A name without a word (an old entry, a newer server) is shown as it is, as today.
2. **Nothing is not "null".** A value that is JSON `null`, or the empty id on the first page, is not shown as a line of its own. Look at every key for the same fault, and say in the pull request which ones had it. A `before` or `after` that is empty says so in the words the log uses for "none" already; if it has none, a dash.
3. **A guard.** A new field without a word fails a test. Choose the cheapest that is complete: the names as constants or a list in one place of `server/` or `contracts/`, which the writers use and the portal's test walks over in both languages. State in the pull request how a name can still slip through.

## Constraints

- What is stored in an audit row does not change, neither for new rows nor for old ones.
- The log holds ids and names of fields only, never a value of a person's record; nothing in this prompt may bring one in (D17).
- The text is data: it is drawn as escaped text, as today.
- Wrong: turning a stored name into words by splitting it at its capitals.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The pull request holds a table: stored name, where it is written, the word in Vietnamese and in English, the key and whether it was there before
- [ ] A test shows an entry with several fields in both languages, one with an unknown name, and one with `null`; each fails without the change
- [ ] The guard was seen to fail with a made-up field and that was taken back
- [ ] `tests/wasm/Nx.Web.Tests`, the identity tests of `tests/server/Nx.Application.Tests`, the architecture tests and `wasm/Nx.Web/e2e/smoke.mjs` pass on the final code; what only CI can run is named

## Verification

Build each changed project and run its tests with `-c Release`, one command at a time. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The layout of the log, its filters and its paging; words of the actions.
