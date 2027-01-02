# 892 — The plain dialogs of the app share one frame

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 877 merged (the control `DialogFrame`). 891 runs at the same time and edits the session, its ports and view models.
> **Declared paths:**
> - `ui/Nx.UI.Components/Controls/DialogFrame.axaml`, `DialogFrame.axaml.cs`
> - `ui/Nx.UI.Components/Views/**/*Dialog*.axaml` and their code-behind
> - `ui/Nx.UI.Components/Views/Shell/**`: only what paints the safe area of a full-page dialog
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. About twenty dialogs still draw the scrim, the card and the head by hand, so a change of look has to be made in each of them.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One dialog frame control (CU13)

**What is wrong.** 33 view files in ui/Nx.UI.Components set DialogBehavior.IsDialog by hand. Most then repeat the same scrim, centred card (SidebarBg, BorderStrong, RadiusLarge, ShadowFloat) and title row with a close button; compare lines 8-28 of Views/Rooms/RoomNotifyLevelDialogView.axaml and lines 7-27 of RoomDisappearingDialogView.axaml, which are the same but for the title. Six files share the exact header line; widths vary by 20 px (380, 400, 420, 440). Behaviour was unified earlier, appearance was not.

**Checked by a second reader.** The shared frame is real (33 views with DialogBehavior.IsDialog; two dialogs equal up to the title). Two risks: StartupBuildHeadlessTests and FieldFrameHeadlessTests look for the scrim border and GetIsDialog on a Control, so the attached property must sit on an element of the visual tree. The width varies for a reason in some of them.

**Do.** The control is on master and three dialogs of `Views/Rooms` use it. Convert the others that have the same scrim, card and head: at least `MuteConversationDialogView` and `ChannelFriendRequestDialogView`; look at every other `*Dialog*View.axaml` that sets `DialogBehavior.IsDialog` by hand and make a table: converted, or not and why. Full-page dialogs carry the classes `page` or `plain` on the scrim, which `AppShellView.PaintSafeArea` reads: convert one only if the control can carry the classes there without a special case. Where the accessible name of the close button or of the dialog is today bound to the title or to a text of its own, it stays the same text. Menus, sheets, the photo viewer, onboarding and `DangerConfirmDialogView` stay.

**Mind.** Focus and compact-layout rules sit on today's outer Border, and headless tests look up named borders. Convert a few per PR. File count is an estimate.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Nobody sees a difference: take a picture of each converted dialog before and after, light and dark, at the width of a desktop and of a phone, with invented names; compare them by script and name every pixel that moved on purpose in the pull request. Do not commit the pictures.
- Focus on opening, Tab inside the dialog, Escape, Enter as today, the back button of Android, the tap beside it and the return of the focus stay.
- The control grows no property that only one dialog uses. A dialog that would need one is left as it is.
- The control stays compiled and trimming-safe (D6).
- A few dialogs for each commit.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The table test of prompt 877 runs every converted dialog through opening, Tab, Escape, the tap beside it and the return of the focus
- [ ] The pull request holds the table of all dialogs with the reason for each that was left
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
