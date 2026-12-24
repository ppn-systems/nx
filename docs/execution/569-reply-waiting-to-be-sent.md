# 569 — A reply to a customer that has not left yet says so

> **Type:** fix (client)
> **Scope:** the delivery mark of an outbound message in a customer conversation
> **Depends on:** nothing open. Prompts 566 (polls), 568 and 570 run at the same time; 566 also edits `ui/Nx.UI.ViewModels/Workspace/`, the resx files and `app/Nx.Shell/Services/`. Keep edits in shared files additive.
> **Declared paths:**
> - `app/Nx.Shell/Services/Omnichannel/`
> - `app/Nx.Shell/Services/Composer/`
> - `ui/Nx.UI.Core/Models/`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/`
> - `ui/Nx.UI.Components/Views/Timeline/`
> - `ui/Nx.UI.Showcase/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/569-reply-waiting-to-be-sent.md`

## Findings (origin/master 9579ac7a)

1. The server stores an outbound message as `DeliveryState.Pending` and the connector turns it into Sent, Failed or PartiallySent. The app maps Pending to `MessageDeliveryState.Sent` (`OmnichannelModelMapper.cs:165-171`), and the reply of the send itself also gives Sent (`ChatMessageSendService.BuildSent`, `AttachmentSessionService`). A reply that waits in the queue, because the connection is down, throttled or its connector is stopped, therefore reads "Đã gửi".
2. Pending jobs have no age limit, so this can be wrong for hours. The agent believes the customer was answered.
3. `MessageDeliveryState.Sent` is also a rule elsewhere: recall, reactions, disappearing messages, forwarding, "seen by" (`MessageActionPolicy`, `ChannelReactionSessionService`, `RoomTimelines`, `RoomList`, `MessageForwarder`, `SeenByProjector`). Those rules are right as they are.

## Tasks

1. Give `ChatMessageItem` a flag that says the server holds the message and the platform has not taken it yet. Set it from Pending on an outbound message, and on the row built from a successful send into a customer conversation (text and file), so the mark never goes from sent back to waiting. An internal note never has it. The delivery state itself stays as it is, so none of the rules in finding 3 changes.
2. While the flag is set, the bubble shows a waiting mark of its own kind instead of the single check, with the accessible name and the details text "Đang chờ gửi" / "Waiting to be sent". It becomes the check, or the failure, when the server's change arrives, without reloading the conversation.
3. A row restored from the local cache does not claim to be sent or waiting beyond what the cache knows; the next load decides. Say in the PR what the cache holds.
4. The mark follows the existing colours and sizes; no animation.

## Definition of done

- Tests from the snapshot to the bubble: Pending, Sent, Failed, PartiallySent, None, an inbound message, an internal note.
- A test through the session: a text reply and a file reply to a customer are waiting right after the send, and sent after the pushed change; an internal room's own message shows the check at once.
- A change that arrives before the reply of the send must not leave the row waiting; test that order.
- Recall, reaction and forward answer the same for a waiting message as before; a test for each that would fail if the flag had been made a new state.
- Every exhaustive switch and the accessible names are covered.

## Constraints

No wire change, no server change, no branch on the platform (D15).

## Verification

Build and test `tests/app/Nx.UI.Tests`, then `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

An age limit for queued replies, cancelling a queued reply, showing the state of the channel to agents.
