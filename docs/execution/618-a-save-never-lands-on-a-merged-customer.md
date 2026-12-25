# 618 — customer details: a save never lands on a merged customer, and the members of a group stay current

- **Type:** fix
- **Scope:** server (contact update) and client (customer details)
- **Depends on:** none
- **Declared paths:**
  - `server/Nx.Application/Omnichannel/Inbox/InboxService.cs`
  - `server/Nx.Abstractions/Omnichannel/IInboxService.cs`, `server/Nx.Abstractions/Persistence/Omnichannel/IInboxQueryStore.cs`
  - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboxQueryStore.cs`, `InboxQuerySql.cs`
  - `app/Nx.Shell/Services/Omnichannel/ChannelContactSessionService.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerInfoViewModel.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/GroupParticipantsViewModel.cs`
  - `ui/Nx.UI.ViewModels/Workspace/SessionEvents/RoomSessionEvents.cs`, `ui/Nx.UI.ViewModels/Workspace/Refresh/WorkspaceRefresher.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs`
  - `ui/Nx.UI.Core/Resources/Strings.resx`, `Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (only if no existing text fits)
  - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`, `tests/app/Nx.UI.Tests/**`

## Findings (read on `origin/master` 9ced957b; nothing was reproduced)

1. **A save made just after a merge writes the old name and phone onto the customer that stays.** `InboxService.UpdateContactAsync` reads the contact through the merge chain and updates `existing.Id`, and `PostgresInboxQueryStore.UpdateContactAsync` resolves once more. An agent whose device has not yet heard of the merge saves the form of the merged-away customer over the survivor. Found by the review of pull request 792.
2. **`ChannelContactSessionService.OnPush` checks the contact id on a copy and writes without checking again.** A list sync on another thread between the two gives the new contact the old one's name and phone. The two other writers of that class guard inside the update.
3. **Three lines of 792 have no test** (review notes): the reset of the "copied" mark when the contact changes, the `running.Contact == …` condition for a request of the old contact that is still out, and the re-read of the room before `FollowContact`.
4. **The members of a customer group are read once.** `GroupParticipantsViewModel` loads when the conversation or the details open and never again: somebody who writes for the first time, or a change during a lost connection, does not show until the agent switches the conversation.

## Decided

- An update names the customer it was made for. When that customer has been merged into another one, the answer is `Conflict` and nothing is written, also when the merge commits between the read and the write: the decision is made on the locked row. Whoever may not see the customer still gets `NotFound`, so the answer tells nobody of a merge they may not see. Reading a merged customer keeps leading to the survivor.
- On `Conflict` the app tells the agent that the customer was merged meanwhile, loads the customer that stays, and shows its name and phone; what was typed is not saved and is not sent again by itself. Check first what the form does with `Conflict` today (792) and reuse it.
- `OnPush` guards inside the update like its neighbours.
- The open members section reads again after a reconnect and when a message arrives in that conversation from a sender who is not in the list, at most once in 10 seconds with one trailing read. The rows on screen stay until the answer replaces them, without a loading state; a failed quiet read keeps them and shows no error. Closed details read nothing.

## Definition of done

- [ ] Server: update of a merged customer, of one merged twice, of the survivor, merge between read and write (PostgreSQL, two connections), agent without sight of the survivor, other organization; the in-memory double answers the same.
- [ ] Client: save answered with `Conflict` through the socket service to the form; the race of finding 2; the three missing tests of finding 3.
- [ ] Members: new sender, known sender (no read), burst (one read and one trailing), reconnect, switch of conversation during a quiet read, failure, closed details.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No migration and no wire change; if a new answer needs one, stop and report. Lock order: conversation, then contact. No name or phone in logs.

## Verification

`Nx.Application.Tests` (with PostgreSQL), `Nx.UI.Tests`, `Nx.Architecture.Tests`, plus a build of `app/Nx.Desktop`.

## Out of scope

Undoing a merge, two agents editing the same customer at once. Prompt 615 also adds a call to `RoomSessionEvents.cs`.
