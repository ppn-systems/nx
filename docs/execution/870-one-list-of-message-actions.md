# 870 — The actions of a message stand in one list for the mouse and for the phone

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** nothing. 861, 868, 869, 871 and 872 run at the same time in other parts of the app.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.Components/Views/Timeline/**`
> - `ui/Nx.UI.Components/**`: the new shared view and its style
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules}/**`

**Skills:** `avalonia-client`, `chat-rules`, `omnichannel`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A new action of a message has to be written in two places today, and the two lists already stand in a different order.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One list of message actions for the hover bar and the phone sheet (CU10)

**What is wrong.** Actions are written by hand in Views/Timeline/Rows/MessageActionsBar.axaml (copy 151, pin 163, edit 175, recall 187, star 199, details 210, delete 222) and again in Dialogs/MessageActionSheetView.axaml (149-228). Their order already differs (recall before star, and after details). The avalonia-client skill asks people to remember to change both.

**Checked by a second reader.** True: the two menus already differ in order (bar: recall, star, details; sheet: details, recall, star). An icon key from a view model cannot be bound to PathIcon.Data; the client has no such lookup yet and resources may not move into view models.

**Do.** MessageEntryViewModel.BuildMenuActions() returns on opening a list of MessageMenuAction (enum kind, label, command, danger), filtered and in one order. One shared MessageMenuItemView in Components maps the kind to its icon resource, in a small switch or styles, and is used by the flyout of MessageActionsBar and by MessageActionSheetView with a phone style class. Quick reactions, reply, share stay. Keep the button name CopyMessageTextButton for the tests.

**Mind.** Building a list per row costs memory: build it only when a menu opens. Headless tests find buttons by name.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Who sees which action, in which kind of room, on whose message and until when does not change. The pull request holds the table: each action, its condition, before and after, for both lists.
- The one order is: reply and reactions as today, then copy, pin, edit, star, details, recall, delete. An action that is not named here stands before details. What takes something away stands last, in the danger colour.
- The list is built when the menu opens, never for a row that scrolls by.
- 44 px for each line on a phone; keyboard and screen reader as today.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One test table runs both menus over the same messages (own, of another, recalled, removed file, customer room, private room, without rights) and gets the same actions in the same order
- [ ] A test counts that no list is built while the timeline scrolls
- [ ] Pictures of both menus, light and dark, with invented names
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
