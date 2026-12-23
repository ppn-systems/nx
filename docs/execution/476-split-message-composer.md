# 476 — Split the message composer view model

> **Type:** refactor
> **Scope:** ui
> **Depends on:** nothing (469 is on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`
> - callers of a member that moves, only for that call: `ui/Nx.UI.ViewModels/Workspace/**` except `Timeline/**`, `ui/Nx.UI.Components/**`
> - `tests/app/Nx.UI.Tests/**`, only where a moved member is used, and new tests for what moved
> - `tests/architecture/Nx.Architecture.Tests/**` only if a guard names a moved file

Read the `avalonia-client` and `chat-rules` skills first.

## Findings

On `master` at df3b75bd `MessageComposerViewModel.cs` has 828 lines although most panels already have their own view model. Still in it:

- sending: taking text, quote and files out, sending, showing the result, and putting everything back when the send failed or the room changed (`SendMessageAsync`, `Show`, `TryRestoreLateReply`, `SendPlainMessageDirectAsync`), about 200 lines;
- drafts: saving, restoring and forgetting a room's text, quote and mode (`SaveActiveDraft`, `RestoreDraftForRoom`, `ForgetRoom`, `LeaveActiveRoom`);
- the quote being answered (`ActiveQuoteReply`, `StartQuoteReply`, `RefreshQuoteAuthor`);
- the rules for when sending is allowed (`CanSend`, `IsSendBlocked`, the reply window, the channel refusal).

## Tasks

1. Move sending and drafts into classes of their own next to the file, each with one reason to change and only the collaborators it uses. Move the quote or the send rules when that leaves a class with a clear name; otherwise leave them and say why in the PR.
2. Callers use the new class where that removes a forwarding method. No forwarding method stays only for a test.
3. Delete what turns out unused.

## Constraints

- No behaviour change: what is cleared before the send and what comes back after a failure, in which room, in which order and on which thread; the Vietnamese preedit text (`ComposerPreeditText`) and the caret; the internal-note mode, which must never send to the customer. If you find a defect, report it in the PR and do not fix it here.
- A name used in a view binding stays unless the compiled binding is changed with it.
- No partial class as a way to split, no new interface with one implementation, no service locator, no event where a call is enough.
- Existing assertions stay. A test that only repeats the old structure may go; name it in the PR.

## Definition of done

- [ ] The view model holds the input state, the commands and the child view models; the PR lists each new class with its one responsibility and its line count
- [ ] Tests exist, and fail without the line that does it, for: a failed send puts text, quote and files back in their own room after a room change; text typed during the send is kept; an internal note never takes the public path. Add the ones missing
- [ ] No unused member is left behind
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- The timeline (475 and 476 run at the same time) and the panels that already have their own view model.
