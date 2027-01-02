# 871 — Dialogs of a room share one frame

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 862 merged. 861, 868, 869, 870 and 872 run at the same time; 868 may edit the member rows in `AddRoomMembersDialogView.axaml` and `CreateGroupDialogView.axaml`, leave these two alone.
> **Declared paths:**
> - `ui/Nx.UI.Components/Controls/**`, the theme file that lists the control styles, `ui/Nx.UI.Components/Views/Rooms/**`
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Every new dialog begins by copying thirty lines of another one, so a change of look has to be made in thirty files.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One dialog frame control (CU13)

**What is wrong.** 33 view files in ui/Nx.UI.Components set DialogBehavior.IsDialog by hand. Most then repeat the same scrim, centred card (SidebarBg, BorderStrong, RadiusLarge, ShadowFloat) and title row with a close button; compare lines 8-28 of Views/Rooms/RoomNotifyLevelDialogView.axaml and lines 7-27 of RoomDisappearingDialogView.axaml, which are the same but for the title. Six files share the exact header line; widths vary by 20 px (380, 400, 420, 440). Behaviour was unified earlier, appearance was not.

**Checked by a second reader.** The shared frame is real (33 views with DialogBehavior.IsDialog; two dialogs equal up to the title). Two risks: StartupBuildHeadlessTests and FieldFrameHeadlessTests look for the scrim border and GetIsDialog on a Control, so the attached property must sit on an element of the visual tree. The width varies for a reason in some of them.

**Do.** `DialogFrame` as a `TemplatedControl` in `Components/Controls` with `Title`, `Close`, `MaxWidth`, `Footer` and `CloseOnTapBeside`; its template holds the scrim `Border`, on which `DialogBehavior` is set. In this prompt: the control and the dialogs of `Views/Rooms` with the same header, except the two named under "Depends on". The others follow later. Photo viewer, sheets, onboarding and the confirmation stay.

**Mind.** Focus and compact-layout rules sit on today's outer Border, and headless tests look up named borders. Convert a few per PR. File count is an estimate.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Nobody sees a difference: pictures of each converted dialog before and after, light and dark, at the width of a desktop and of a phone, with invented names; name every pixel that moved on purpose.
- Focus on opening, Tab inside the dialog, Escape, the back button of Android, the tap beside it and the return of the focus stay, and the headless tests that look for the scrim find it.
- The control is compiled and trimming-safe (D6): no reflection binding in its template.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One test table runs every converted dialog through opening, Tab, Escape, the tap beside it and the return of the focus
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
