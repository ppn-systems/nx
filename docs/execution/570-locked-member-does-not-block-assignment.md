# 570 — A locked member no longer blocks assigning or saving the routing settings

> **Type:** fix (omnichannel)
> **Scope:** the check of target members in two server commands
> **Depends on:** nothing open. Prompts 566, 568 and 569 run at the same time and do not touch these files, except `tests/server/Nx.Application.Tests` and `Nx.Server.TestDoubles`, where edits stay additive.
> **Declared paths:**
> - `server/Nx.Application/Omnichannel/Conversations/`
> - `server/Nx.Application/Omnichannel/Routing/`
> - `server/Nx.Application/Omnichannel/Internal/`
> - `server/Nx.Application/Chat/OrganizationMemberValidator.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/`
> - `tests/server/`
> - `docs/execution/570-locked-member-does-not-block-assignment.md`

## Findings (origin/master 9579ac7a)

1. `SetConversationAssignees` carries the whole new list. The app sends the present assignees plus the added one (`OmnichannelAssignmentViewModel.cs:272, 378-384`), and `ConversationWorkflowService.SetAssigneesAsync` refuses the whole command when any id is not Active (`:86-92`). So once an assignee is locked, a supervisor cannot add a colleague; with two locked assignees, removing one is refused as well, and only "unassign all" works.
2. `RoutingSettingsService.SetSettingsAsync` does the same with the routing pool. The portal sends the whole pool (`RoutingScreen.SaveAsync`), so after a member of the pool is locked, no routing setting of that account can be saved, with a general error that does not name the cause.
3. Automatic assignment already skips members who are not Active (`RoutingEngine.cs:276-299`), so a locked member who stays in the pool receives nothing.

## Tasks

1. **Assignees**: a member who is not Active and already is an assignee of that conversation is dropped from the new list instead of failing the command; the active ones are stored. One who is not Active and is not an assignee is refused as today, and so is an unknown id or one of another organization. A command that names only locked present assignees leaves the conversation without an assignee: that is the outcome the caller sees, not an error.
2. **Routing pool**: a member who is not Active and already is in the pool of that account is accepted and kept with the sent values, so that unlocking brings the member back; a newly added one who is not Active is refused as today.
3. Decide "already is" on data read for the command, and make sure that a member who is taken off by someone else in between cannot be brought back in a harmful way: say in the PR which race remains and why it does no harm, or close it inside the transaction.
4. Keep the shared validator's meaning for its other callers. The rule is written once if both commands can share it without a flag argument that changes meaning.

## Definition of done

- Service tests for both commands: locked and present, locked and new, unknown, other organization, two locked with one removed, only locked ones, an active addition beside a locked one. Each new case fails without the change.
- The result still names nobody and gives the same status codes as today for the refused cases.
- An integration test for the store if its SQL changes.

## Constraints

No wire change, no migration, no client change. Lock order: conversation, then contact.

## Verification

Build and test `tests/server/Nx.Application.Tests` and `tests/server/Nx.Host.Tests` (say what needed Docker), then `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

Releasing the conversations of a locked member (an owner decision is pending), members who lost the inbox permission, a history of assignments.
