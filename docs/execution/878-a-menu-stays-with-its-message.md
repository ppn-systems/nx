# 878 — The menu of a message acts on that message or on none

> **Type:** fix
> **Scope:** `client`
> **Depends on:** 870 merged. 869, 872 and 873 run at the same time in other parts of the app.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.Components/Views/Timeline/**`
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules}/**`

**Skills:** `avalonia-client`, `chat-rules`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Somebody who opens the menu of a message while new messages arrive must not delete another one.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. An open menu of a message can act on another message (H3)

**What is wrong.** `ui/Nx.UI.Components/Views/Timeline/Rows/MessageActionsBar.axaml.cs`: while the menu is open, a change of the data context builds the list again for the new row. If the list control uses the row for another message while the menu is open, "Delete for me" and "Recall" act on that other message. If the row goes away, the menu stays open and empty. Found in the review of prompt 870 (https://github.com/ppn-systems/nx/pull/1169, notes 1, 4 and 6); it was so before 870.

**Checked by a second reader.** Read in the code; whether the list control really reuses a row under an open menu was not tried. Find out first, with a headless test that lets messages arrive and scrolls while the menu is open.

**Do.** The menu belongs to the message it was opened on. While the row shows that message, it follows the row; when the row shows another message or none, the menu closes and nothing runs. The same holds for the sheet of the phone, for the picker of reactions and for the confirmation that follows a choice: what is confirmed is the message that was chosen. "Copy" is listed only when this device can copy (`CopyTextCommand` is there).

**Mind.** A row gets a new view model for the same message often (read, pinned, sent): the menu stays open then, as the tests of 870 ask.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Nothing is built or subscribed for a row that only scrolls by.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test opens the menu, lets the row show another message, and finds the menu closed and no command run; with a new view model for the same message it stays open and keeps the focus
- [ ] `BuildMenuActions` is tested directly for recalled messages, removed files, failed and not yet sent messages and oversee mode (note 3 of the review)
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
