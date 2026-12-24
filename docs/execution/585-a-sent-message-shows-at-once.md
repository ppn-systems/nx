# 585: a message is in the conversation from the moment it is sent

**Type:** feat (client, composer)
**Scope:** what the client shows and keeps between pressing Send and the server's answer.
**Depends on:** PR 751 (prompt 579) changes the attachment tray and is open; it is merged into your branch when I say so.
**Declared paths:**
- `ui/Nx.UI.ViewModels/Workspace/Composer/`
- `ui/Nx.UI.ViewModels/Workspace/State/`
- `ui/Nx.UI.ViewModels/Workspace/Timeline/`
- `ui/Nx.UI.Core/Models/` (delivery state), `ui/Nx.UI.Storage/` (only the kept messages)
- `ui/Nx.UI.Components/` (the message row's state line, `Behaviors/ComposerKeyboardBehavior.cs`)
- `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
- `app/Nx.Shell/Services/Composer/`
- `tests/app/Nx.UI.Tests/`
- `docs/execution/585-a-sent-message-shows-at-once.md`

## Findings

1. `ComposerSender.SendComposerAsync` clears the text, the files and the quote and discards the saved draft, and only then awaits the send. The row in the conversation is made by `Show` from the result. During a large upload or on a slow network the message is therefore nowhere: not in the composer, not in the conversation.
2. The copy kept on the device (`KeptMessages`, prompt 428) is made from a result too. If the app is closed, or a phone ends it, while the send runs, the text is lost: the draft is already gone.
3. There is one composer, and its command does not run twice (`AllowConcurrentExecutions = false`). While one send runs, Send is greyed and Enter does nothing and says nothing (`ComposerKeyboardBehavior` marks the key handled), in this room and in every other room.
4. Prompt 109 records that own messages are not shown before the answer. It is a description, not a decision to keep it that way.

## Decided

- **Shown at once.** Before the first await each message of the send has its row in the room it was sent to, in the state `Sending`, with its files and quote. The answer settles that same row by the client message id: sent, refused or not confirmed, exactly as today. A push of the member's own message that arrives before the answer settles it as well and makes no second row.
- **Kept at once.** The same row is kept on the device from that moment by the present mechanism and its limits (files above the present size limits are not written). After a restart it comes back as "not confirmed" and is offered as such messages are today. Nothing is sent again by itself.
- **Not blocked.** The composer is free again as soon as the rows are made. Sends of one room go out one after the other, in the order they were pressed; a slow one in one room does not hold back another room.
- A row that is still being sent offers neither "send again" nor "remove".
- What exists stays: the text goes back into an empty composer when the send ended at once without reaching the server (then the row goes away and there is no copy of it left), the notice for strangers, the files behind a refused one being held, the expiry in disappearing rooms, internal notes, sign-out during a send, and closing or losing the room while the send runs.
- Reactions, edits, stickers and other bodies that do not come from the text box follow the same way if they already share the code (`SendBodyAsync`); if they do not, leave them.

## Tasks

1. Read prompt 428 and the tests around `KeptMessages`, `TryRestoreLateReply` and `Settle` before you change anything, and write down in the PR which of their rules touch this change.
2. Implement as decided. Prefer extending `KeptMessages`, `Show` and `Settle` over a second list of pending messages.
3. If a part cannot be done within the declared paths, stop that part and open a `blocked` issue.

## Definition of done

- [ ] While a send has not been answered: the row is in the conversation in state `Sending`, the composer is empty and accepts and sends a next message, also in another room, and the first room's order is kept.
- [ ] Answered: exactly one row in every order of answer and push, for text, for one file and for several files, also when the member has moved to another room.
- [ ] The app ends while sending (store reopened in a test): the text is there after the start, once, as not confirmed.
- [ ] Refused, offline at once, time limit, room closed, sign-out and disappearing room: each has a test for the row and for what stays on the device.
- [ ] Enter during a send sends or writes; it is never swallowed.
- [ ] A file upload shows that it is being sent. A percentage is not asked for.
- [ ] The present composer, outbox and timeline tests pass; a test that has to change is listed in the PR with the reason.
- [ ] Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D11, D13. Skills `avalonia-client`, `chat-rules`, `testing`. The server keeps the final word on order: a row being sent stands at the end and takes its place when it has its number.
- View-model tests with background work use the single-thread attributes the test project has; waits of 30 s.

## Verification

`tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`. The mobile heads build only in CI.

## Out of scope

- Sending again by itself after a restart or a reconnect; an upload percentage; cancelling a running upload; any server or wire change.
