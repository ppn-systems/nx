# 755 — A new customer's first message notifies once

> **Type:** fix
> **Scope:** `app/shell`, omnichannel
> **Depends on:** none; runs beside 738, 746 and 750 (750 may add lines to the same session files: keep yours small)
> **Declared paths:**
> - `app/Nx.Shell/Services/Omnichannel/`
> - `app/Nx.Shell/Services/Session/SocketWorkspaceSession.cs`, `SocketWorkspaceSession.Omnichannel.cs`
> - `tests/app/Nx.UI.Tests/`
> - `.agents/skills/omnichannel/`, `.agents/skills/avalonia-client/` (only a line this change makes wrong or a rule no test shows)

## Context

When somebody writes to the shop for the first time, the Host pushes the message and then the new conversation. The app does not know the conversation yet, so it drops the message. The list then shows the conversation as unread, but the desktop gives no notification and no sound: exactly for a new customer. Friend requests from Zalo (a later prompt) nearly always come from new people and would be silent for the same reason.

## Findings

Read at e213938d; look lines up again by name.

- `app/Nx.Shell/Services/Omnichannel/OmnichannelPushMapper.cs:29-41`: `TryMapMessage` returns false for an unknown conversation. It only calls `NoteCustomerMessage`, so the unread count is right later.
- `app/Nx.Shell/Services/Session/SocketWorkspaceSession.Omnichannel.cs:77-85`: only a mapped message is persisted and raised through `MessageReceived`. The notification hangs on that event (`RoomSessionEvents.OnSessionMessageReceived`).
- `OnConversationPush` in the same file adds the room, persists it and raises `RoomChanged`. Nothing there looks for a message that waited.
- `OnConversationPush` returns at once when `IsCustomerAccessWithheld`; `OnConversationRemovedPush` drops a conversation.

Not checked: whether the Host can push the conversation before the message, and what else calls `Push` on the room store (a list reload, `MakeOmnichannelConversationKnownAsync`). Check both before you write code.

## Tasks

1. Keep a pushed message of an unknown conversation until the conversation is there, then handle it exactly like any other push: mapped, persisted, raised once through `MessageReceived`, after the room is in the store and `RoomChanged` was raised.
2. Every way in which the conversation can become known releases it, not only the push, or the PR says which way does not and why that is right.
3. Bounds: a few messages per conversation and a small number of conversations, in order of `Seq`, the same message (by id) only once, newest state wins when it was edited or recalled while waiting; a recalled one is not notified. A message that waited longer than about a minute is stored but does not notify. Take the time from `TimeProvider`.
4. Forget what waits at sign-out, when the account changes, when customer access is withheld, and when the conversation is removed. Nothing of it is written to disk or the log.
5. The unread count must not change: `NoteCustomerMessage` already counted the message when it arrived. It must not count twice.
6. The existing notification rules stay as they are: own messages, muted conversations, the open conversation, the privacy setting.

## Out of scope

The server, push to phones, the texts of notifications.

## Definition of done

- Tests on the session or the mapper with a fake socket: first message then conversation gives one `MessageReceived`, in this order; unread is 1, not 2; two messages before the conversation come in order; the same message twice comes once; recalled while waiting does not notify; conversation first behaves as today; removed, withheld and signed out give nothing; the bounds hold.
- The main test fails when your change is reverted; say so in the PR.
- `dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release`, the affected classes of `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests` pass, one command at a time.
- A draft pull request with green `CI gate`.
