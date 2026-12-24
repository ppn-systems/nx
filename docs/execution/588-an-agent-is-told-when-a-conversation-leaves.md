# 588 — An agent is told when a customer conversation leaves them

> **Type:** fix (customer inbox)
> **Scope:** a server event with the conversation's id for members who could see a conversation and no longer can, and what the app does with it
> **Depends on:** prompts 583 and 584. 583 is merged. 584 is PR 763, approved: until it is on `origin/master`, start from its head and merge `origin/master` afterwards.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/`
> - `server/Nx.Domain/Omnichannel/`
> - `server/Nx.Abstractions/Omnichannel/`, `server/Nx.Abstractions/Persistence/Omnichannel/`
> - `server/Nx.Application/Omnichannel/`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/`
> - `server/Nx.Handlers/Realtime/`
> - `server/Nx.Host/Composition/`, `server/Nx.Host/Omnichannel/` (wiring only)
> - `socket/Nx.Socket/Abstractions/`, `socket/Nx.Socket/Omnichannel/`
> - `app/Nx.Shell/Services/Omnichannel/`, `app/Nx.Shell/Services/Session/`
> - `ui/Nx.UI.Showcase/` (only if an interface member forces it)
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomCloser.cs`, `ui/Nx.UI.ViewModels/Workspace/SessionEvents/OmnichannelSessionEvents.cs` (only if the path of finding 4 needs it)
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomInChatSearchViewModel.cs` (task 7)
> - `tests/contracts/`, `tests/server/`, `tests/socket/`, `tests/app/Nx.UI.Tests/`
> - `docs/execution/588-an-agent-is-told-when-a-conversation-leaves.md`

## Findings (by reading)

1. `ConversationWorkflowService.SetAssigneesAsync` writes the new assignees and publishes one `ConversationChangedEvent`. The audience is resolved after the write, so with the visibility `AssignedOnly`, or `AssignedAndUnassigned` once somebody holds the conversation, the member who was taken off receives nothing. Their list and open screen go on showing the conversation with themselves as assignee, its history and the contact's details, and the customer seems to have gone quiet. It ends at a reconnect or a refused action.
2. The same happens to everyone else under `AssignedAndUnassigned` when an unassigned conversation, which all of them see, is given to one of them: by hand, by a claim (`ConversationClaim`), by routing (`RoutingEngine`). The row stays in the others' lists as unassigned.
3. A resolved conversation that a customer reopens under automatic routing loses its assignees in the message transaction (`MessageAppendSql`). Under `AssignedOnly` the earlier assignee is not told.
4. The client already has the path for a conversation that is gone: `OmnichannelRoomSessionService.DropIfGoneAsync` (memory, store, `ConversationGone`, `RoomCloser.CloseGone`). It runs only after a refused load. With a full list page `CarryOver` can keep such a row even after a list sync.
5. `ConversationChangedEvent` carries the preview and the new assignees, which the visibility setting hides from these members. They must not get it.
6. Prompt 584 added, for a conversation that is taken away, `ComposerSender.TakenRooms` (counts `OmnichannelConversationGone`) and `CustomerStoreGate`. Raise the same event; do not build a second rule.
7. In-room search: when a failed next page follows pages that found nothing, `HasNoResults` can stay set beside the error, so the screen says both (left over from prompt 589).

## Decided

- A new unsolicited event `ConversationRemovedEvent` with the conversation's id and nothing else, on the next free opcode of the event range (after `0x480A`).
- It goes to members who were in the audience before the change and are not after it. Before: the assignees read inside the transaction that replaced them; everyone in the organization's omnichannel group when there were none and the visibility is `AssignedAndUnassigned`. After: `VisibilityPolicy` as it stands. Members with `omnichannel.conversation.assign` always see it and never get the event.
- Nothing is sent when the visibility is `All`, and nothing on an ordinary message or change without a change of assignees: the event must not tell a member that a conversation they cannot see is active.
- The event carries no reason and no name of who took over.

## Tasks

1. Contract, golden files, round-trip filler, socket client subscription, following the skill `wire-and-handlers`.
2. The stores say which assignees a change replaced, read under the row lock they already take; not a read before the transaction, which can be old. Cover the three paths of the findings.
3. The notifier decides from the audience before and after, resolves the visibility once, and sends per connection like `ConversationAudienceFanOut` does. A failure is logged as the other pushes are and never reaches the caller.
4. Order: a member who is assigned again right away must end with the conversation on screen. Say in the PR how the order of the two events is kept, and what happens when they cross.
5. The app drops the conversation through the path of finding 4, open or not. A later `ConversationChangedEvent` for it puts it back as for a new conversation. Work under way for it (a send, an upload, a load of messages) ends as it does for a conversation that is gone and does not put it back.
6. An event for a conversation the app does not hold does nothing: no notice, no store write.
7. `RoomInChatSearchViewModel`: every failed answer sets `HasNoResults` to false. Test it next to `SearchResultsAllEndedAfterAFailedNextPage_SayNothingAboutWhatWasFound`.

## Definition of done

- PostgreSQL tests: the replaced assignees come from the locked row (two changes at the same time each report what they replaced); a reopening message reports the assignees it cleared, and none when it cleared none; a second organization is unaffected.
- Host tests over the real socket, for each of `All`, `AssignedAndUnassigned`, `AssignedOnly`: who gets the removal, who gets the change, and that nobody gets both; a manager and a member without the read right get no removal; an ordinary message sends none.
- App tests through the real session with the fake socket: the conversation leaves the list, the store and the screen, the draft follows today's rule, the notice shows once; the later change puts it back.
- Each rule fails a test when taken out.

## Constraints

- D9, D15 (nothing branches on the platform), D17: ids only, on the wire and in logs.
- No migration. No added read on the path of an ordinary inbound message.

## Verification

- `tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/socket/Nx.Socket.Tests`, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`; say what needs Docker.

## Out of scope

- A change of the visibility setting itself while members are signed in; name in the PR what the app shows then.
- A push notification to the phone of the member who was taken off.
- Releasing the conversations of a locked member.
