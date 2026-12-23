# 475 — Split the message timeline view model

> **Type:** refactor
> **Scope:** ui
> **Depends on:** nothing (469 is on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`
> - callers of a member that moves, only for that call: `ui/Nx.UI.ViewModels/Workspace/**` except `Composer/**`, `ui/Nx.UI.Components/**`
> - `tests/app/Nx.UI.Tests/**`, only where a moved member is used, and new tests for what moved
> - `tests/architecture/Nx.Architecture.Tests/**` only if a guard names a moved file

Read the `avalonia-client` and `chat-rules` skills first.

## Findings

On `master` at df3b75bd `MessageTimelineViewModel.cs` has 886 lines. Besides the rows on screen it holds:

- what a member does to one message: pin, star, react, copy, send again, remove unsent, delete for me;
- when and up to where the open room is marked read (`_marking`, `MarkRoomReadIfNeededAsync`, `MarkSeenRoomAsync`, `NoticeWhatIsSeen`);
- how rows get in: older pages, a new or replaced message, a reload, a loaded message window;
- forwarding calls to the photo viewer, the forwarder and the arrivals.

## Tasks

1. Move the first two into classes of their own next to the file, each with one reason to change and only the collaborators it uses. Move the third when it comes out as one class with a clear name; if it does not, leave it and say why in the PR.
2. Callers use the new class where that removes a forwarding method. No forwarding method stays only for a test.
3. Delete what turns out unused.

## Constraints

- No behaviour change: order of cache, store and screen updates, what is awaited, what happens when the room changed meanwhile, and the thread each step runs on stay as they are. If you find a defect, report it in the PR and do not fix it here.
- A name used in a view binding stays unless the compiled binding is changed with it.
- No partial class as a way to split, no new interface with one implementation, no service locator, no event where a call is enough.
- Existing assertions stay. A test that only repeats the old structure may go; name it in the PR.

## Definition of done

- [ ] The view model holds the rows, the scroll and pin display and the child view models; the PR lists each new class with its one responsibility and its line count
- [ ] Each moved asynchronous method that checks the room after an `await` has a test that fails without that check; list them. Add the ones missing
- [ ] No unused member is left behind
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- The composer (475 and 476 run at the same time), the photo viewer, the projection of rows.
