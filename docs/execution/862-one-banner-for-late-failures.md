# 862 — A failure that comes late is told in one banner

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 851 merged. 844, 857 and 861 run at the same time; 861 works in the other view models of the workspace.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/NewChat/**`, `ui/Nx.UI.ViewModels/Workspace/Rooms/{Details,RoomSettings}/**`
> - `ui/Nx.UI.ViewModels/Workspace/**`: only `ForwardLateNotices`, `ActionNotice` and what builds the three dialogs
> - `ui/Nx.UI.Components/**`
> - `ui/Nx.UI.Core/Localization/**`: only texts that go or are joined, both languages
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `chat-rules`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The same banner is drawn six times, and a new dialog has to copy a flag, a command and a banner to report a failure that comes after it closed.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Late failures through the one ActionBanner that already exists (CU8)

**What is wrong.** ui/Nx.UI.Components/Views/Workspace/WorkspaceView.axaml ~305-440 has six copies of a dismissible banner (GroupAvatarNotSet, ActionNotDone, ProfileActionNotDone, GroupNotCreated, GroupProfileNotSaved, DisappearingNotSaved) and three of a plain pill. ActionNotice.Late and ForwardLateNotices already send 16 notices to ActionBanner, yet CreateGroupDialogViewModel (97-105, 169, 299, 315, 386), EditRoomProfileDialogViewModel (92-95, 132, 248) and RoomDisappearingViewModel (64-67, 83, 112) keep their own IsLateFailureVisible and Dismiss.

**Checked by a second reader.** True: six banners with the same markup and three dialogs with their own late flag, while ForwardLateNotices already collects 16 notices. SaveFailureTests asserts the flags at 442 and 469-470 and must move to the banner text.

**Do.** CreateGroupDialogViewModel, EditRoomProfileDialogViewModel and RoomDisappearingViewModel raise their late text to ActionBanner (the group keeps its own sentence with the group name); delete their flags, dismiss commands and three banners. Draw GroupAvatarNotSet, ActionNotDone and ProfileActionNotDone with one NoticeBanner control, since Profile belongs to the shell and stays apart. Keep the x:Name of the remaining borders.

**Mind.** One banner shows only the later of two failures. Workspace/SaveFailureTests.cs (400, 442, 469) asserts the old flags.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- No failure is lost: when a second one arrives while the first is shown, say in the pull request what a person sees, and keep the sentence that names the group.
- The banner is announced to a screen reader as today, and can be closed by keyboard and by touch (44 px).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] Each of the three late failures is seen in the banner by a headless test with the text a person reads, and two failures in a row are covered
- [ ] Pictures of the banner, light and dark, at the width of a desktop and of a phone, with invented names
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
