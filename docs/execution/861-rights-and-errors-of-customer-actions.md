# 861 — The rights and the errors of customer actions leave the contact editor

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 851 merged. 844, 857 and 862 run at the same time; 862 works in `WorkspaceView.axaml` and in the dialogs of groups.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/**`, except `Workspace/Conversations/NewChat/**` and `Workspace/Rooms/{Details,RoomSettings}/**`
> - `ui/Nx.UI.Components/Views/**`: only a binding whose member moved
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,omnichannel}/**`

**Skills:** `avalonia-client`, `omnichannel`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Six parts of the app depend on the editor of a contact only to learn what the member may do, so every new customer feature has to pass through it.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Take the omnichannel error board and rights out of CustomerInfoViewModel (CU12)

**What is wrong.** Workspace/Omnichannel/CustomerCare/CustomerInfoViewModel.cs implements IOmnichannelActions (101-113): it keeps the errors of all omnichannel actions (251-350, 729), holds and broadcasts the member's rights (ApplyOmnichannelPermissions 711), shows account notices (702, 778-801), hosts assignment, merge, friend request, export and channels, and edits the contact. Composer, timeline, room header, attachment tray and conversation list depend on the contact editor only for rights and errors. 'OmnichannelPermissions ?? OmnichannelPermissionSet.Empty' is also repeated 13 times although IOmnichannelWorkspaceSession.cs:34 declares it non-nullable.

**Checked by a second reader.** True: six parts depend on the contact editor for rights and errors. But the null fallback cannot just be dropped: 76 tests use Substitute.For<IWorkspaceSession>, and NSubstitute answers null for a sealed record, so the fallback is a live path there.

**Do.** OmnichannelActions (internal, implements IOmnichannelActions) in Workspace/Omnichannel holds the errors per action and room and the current rights, with an event RightsChanged and the one '?? OmnichannelPermissionSet.Empty'. WorkspaceViewModel, the filters, the availability and the customer parts read Permissions from it; the 13 repeats go. CustomerInfoViewModel gets it by constructor and keeps the contact panel, with pass-throughs for the bound OmnichannelErrorFor. Before CU7.

**Mind.** The order in which rights changes reach the parts matters. Bindings to OmnichannelErrorFor and notices move or need pass-throughs. Test doubles may return null rights (not checked).

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- What each right shows or hides stays the same, also when a right is given or taken while the app is open. The pull request lists who listened to a change of rights before and after, in order.
- The bodies of the errors and where each one is shown do not change.
- Member names of compiled bindings are checked by building `Nx.UI.Components`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test takes a right away while the inbox, the customer list and the composer are open, and each of them follows
- [ ] A test shows that an error of one room is not shown in another
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
