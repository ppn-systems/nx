# 890 — A screen of the portal says what happened by its status, not by the key of a text

> **Type:** refactor
> **Scope:** `wasm`
> **Depends on:** 837-843 merged. 888 runs at the same time in the app, 889 in the activity log of the portal. A later prompt polishes looks and edits css and markup.
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/**` without `AuditLog/`
> - `wasm/Nx.Web/**/*.razor`: only the conditions and properties the two parts name
> - `tests/wasm/Nx.Web.Tests/**`
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/admin-portal/**`

**Skills:** `admin-portal`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Whoever changes the key of a text changes what the page does, and nothing says so; and four screens hold the same timer.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. A screen command returns its status; no screen branches on a text key (PT04)

**What is wrong.** Control flow reads localization keys: CustomerRecordScreen.cs:811 (CrmText.TargetError) and :817 ("Crm_Error_Stale"), CustomerListScreen.cs:588, DealStagesScreen.Pipelines.cs:201 ("Pipelines_Error_Invalid"), RolesScreen.cs:510 ("Roles_Error_Changed" or "Roles_Error_Gone"), Pages/Organization/Announcements.razor:119, Components/People/PersonPage.razor:347 and 350, Components/StaffRecords/StaffSignInTab.razor:21. Cause: ScreenCommand.RunAsync (wasm/Nx.Web.ViewModels/Screens/ScreenCommand.cs, used in 25 files) returns only a bool and drops the OpStatus; CustomerListScreen.WriteDialogAsync already carries the status out by hand.

**Checked by a second reader.** True and worth it, but the list is not right. PersonPage.razor:347-350 compares a missing-field label, not an error. Not named: OverviewBlock.cs:91 (ErrorKey == ForStatus(Forbidden)), ChannelRouting.razor:30 and Members.razor:111. RolesScreen takes its key from its own re-read, not from a status. The return type of RunAsync is used as bool in 25 files and need not change.

**Do.** ScreenCommand gets 'OpStatus? LastStatus', set by RunAsync (null at the start and for a transport failure). Screens keep the meaning as a property beside the error: NeedsReload in CustomerRecordScreen and CustomerListScreen, IsRefused from the status in OverviewBlock, and so on; RolesScreen.RereadAsync returns an enum. Pages read those properties: Announcements.razor:119, StaffSignInTab.razor:21, ChannelRouting.razor:30, Members.razor:111. Guard: no comparison of an *ErrorKey with a literal or constant other than null. Keep the client-side cases that set a key without a status, such as CustomerRecordScreen.cs:720. About 12 files.

**Mind.** One status can map to several texts (TargetRefusalKey joins Invalid, Forbidden and NotFound), so the condition must name all of them. The pages are being redone: do the view models first and the three components with their page.

### 2. One timer that gathers a burst of pushes (PT09)

**What is wrong.** The same `_gather` timer, `_gathering` flag, Gathered/Invalidate and FlushAsync stand in Screens/Crm/CustomerListScreen.cs (l.41, 80, 835-864), CustomerRecordScreen.cs (l.54, 89, about 941-955), CustomerBook/CustomerBookScreen.cs (l.58, 92, 430-452) and DealStagesScreen.cs (l.38, 69, 444-476). Two of them borrow the delay as `CustomerListScreen.Gather` (CustomerRecordScreen.cs:946, DealStagesScreen.cs:470); CustomerBookScreen has its own constant.

**Checked by a second reader.** The four copies are the same down to the condition; two borrow CustomerListScreen.Gather. CustomerRecordScreen also asks that it is not loading, which stays with the caller. AvailabilityScreen is a loop with a delay, not a burst timer.

**Do.** Screens/BurstTimer.cs: constructor (TimeProvider, Func<Task>), public static readonly TimeSpan Delay = 1 s, Signal() (not pushed back by the next one, nothing after Dispose), Dispose(). It clears its waiting flag before the callback. Replace the four; the tests that use CustomerListScreen.Gather and CustomerBookScreen.Gather take BurstTimer.Delay. Leave AvailabilityScreen.

**Mind.** Low. Flush differs per screen and stays there. Existing tests with FakeTimeProvider cover the timing.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- First write down every place that decides by a text key, found in the code of today and not only in the list above, with the statuses that lead to it; put the table into the pull request.
- Where one key stands for several statuses, the new condition names all of them. What a person sees after each status stays.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test fails when a file under `wasm/` compares an `*ErrorKey` with a literal or a constant other than null
- [ ] A test of `BurstTimer` holds: one call for a burst, a second burst gets a second call, nothing after it is disposed
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
