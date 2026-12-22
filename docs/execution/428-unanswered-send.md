# 428 — A send without an answer keeps the message and can be repeated

> **Type:** fix
> **Scope:** ui, app
> **Depends on:** PR #554 (prompt 418) changes the composer: merge it from `master` as soon as it is there, at the latest before the final verification
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`, `Workspace/Timeline/**`, `Workspace/RoomStateCache.cs`, `Workspace/WorkspaceViewModel.cs`, `Workspace/OmnichannelErrorKind.cs`
> - `ui/Nx.UI.Core/**` (models, session interface, localization), `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`
> - `app/Nx.Shell/Services/Composer/**`, `app/Nx.Shell/Services/Session/**`
> - `ui/Nx.UI.Storage/LocalStore/**`: only if a kept message needs it, without a schema change
> - `ui/Nx.UI.Showcase/**`, `tests/app/Nx.UI.Tests/**`

## Findings

Verified by reading, not reproduced: start with failing tests.

- `MessageComposerViewModel.SendMessageAsync` empties the text, the attachments, the quote and the stored draft, and then calls the session. The session throws when the client's own timeout expires, and presumably when the connection is down (check it in `Nx.Socket` and Nalix.SDK). Nothing catches it: no row appears, and what the member wrote is gone. With several attachments the ones after the failing one are gone as well.
- The exception leaves an async command. Prompt 429 handles what the application does with such an exception; here none may leave the send.
- A send the server refuses returns a row with `MessageDeliveryState.Failed`. `TimelineEntryProjector.FormatBottomDeliveryLabel` labels it `DeliverySending`, so a failed message says that it is being sent.
- No action repeats a failed message. An agent types it again, which creates a new client message id.
- The server deduplicates on the client message id for internal rooms and for customer conversations (`InsertAuthoredMessage`, `ON CONFLICT … client_message_id`), so repeating with the same id cannot send twice. Check the same for internal notes and attachments.
- After prompt 423 the server sends nothing at its time limit: an unanswered send really is unknown, and the message may exist.
- Left over by prompt 418: `OmnichannelErrorKind.General` has no user.

## Tasks

1. A send that ends without an answer leaves the message in its room's timeline in a state of its own: not confirmed. Its text, quote, mentions and attachments are kept. A refused message says that it failed, not that it is being sent.
2. Such a message offers "send again", which reuses its client message id, and "remove", which only removes the row on this device. A repeat that the server had already stored ends as sent, once in the timeline. A refusal that cannot succeed by repeating (blocked stranger, closed reply window, no permission) keeps its present behaviour and offers no repeat.
3. When the message arrives by push or sync with that client message id, the row becomes the real one without a second row.
4. Several attachments: one without an answer does not lose the following ones. Decide whether they are sent or kept unsent, keep their order, and say so in the PR.
5. Kept messages survive changing the room and a reload after a reconnect. Surviving a restart is wanted; if the local store cannot hold them without a schema change, list it under Follow-ups.
6. Nothing is repeated automatically beyond what the socket layer does today.
7. Localized texts in both languages. Remove `OmnichannelErrorKind.General`, and the enum if nothing remains.

## Definition of done

- [ ] Tests with a session that throws `TimeoutException` and one that throws the exception of a lost connection: text, internal note, customer message, first and middle attachment. Each fails without the change.
- [ ] Tests for repeat with the same client message id, for the arrival of the original after the repeat and before it, and for removing.
- [ ] The late-reply behaviour of closed reply windows is unchanged.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- An outbox that sends by itself after a reconnect, provider failures of customer messages after they were stored, splitting the composer class. Prompt 426 changes the reload in `WorkspaceViewModel.cs` on another branch: keep edits there small.
