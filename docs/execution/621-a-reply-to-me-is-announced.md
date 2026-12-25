# 621 — notifications: a reply to me is announced, a toast opens its room, Android always registers

- **Type:** fix
- **Scope:** chat event (wire), chat client, Android head
- **Depends on:** none
- **Declared paths:**
  - `contracts/Nx.Contracts.Chat/**` (only the event that announces a new message)
  - `server/Nx.Application/Chat/**`, `server/Nx.Abstractions/Chat/**`, `server/Nx.Abstractions/Persistence/Chat/**`, `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Handlers/**`, `server/Nx.Host/**` (only what carries the new value from the send to that event)
  - `socket/Nx.Socket/Chat/**`, `app/Nx.Shell/Services/**` (its mapping)
  - `ui/Nx.UI.Core/Models/ChatMessageItem.cs`, `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel*.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.PushTarget.cs`
  - `app/Nx.Android/Application.cs`, `app/Nx.Android/MainActivity.cs`, `app/Nx.Android/Push/**`
  - `tests/**` (tests of the above, wire goldens, test doubles)

## Findings (read on `origin/master` 9ced957b; nothing was reproduced)

1. **On a computer, a reply to my message can raise no notification at all.** `RoomStateCache.AppendOrReplaceMessage` knows "this answers me" only when the quoted message is among the rows in memory. In a channel at the level "mentions" that was not opened since the start, only the unread number rises. A phone is told, because the server's `NotificationPolicy` knows who wrote the quoted message.
2. **A click on the in-app toast from the Contacts or Me section shows nothing.** `AppShellViewModel` opens the room with `SelectRoomAsync`, which leaves the section, and both sections hide the conversation. A tapped push goes through `ShowRoomAsync` and works. Prompt 555 noted this and left it out.
3. **Android: a process that starts without the activity has no push source (suspected).** `MainActivity.OnCreate` installs `PushRegistrationHost.TokenSource`, but the shell is started from the `Application` class. When a push or a token rotation starts the process, sessions are restored while the source is still the null one, no push coordinator is made (`SocketWorkspaceSession`, `PushRegistrationHost.IsActive`), the new token is dropped, and an offline sign-out from that process discards nothing.

## Decided

- Finding 1: the event that announces a new message carries the member id of the writer of the quoted message, empty when there is no quote. The server takes it where the send already reads or can read the quoted message without another round trip; find first how the push rows of a send learn it and use the same source. Reads of history and sync do not carry it. The client treats the message as an answer to me when that id is mine; the look into the held rows stays only if something still needs it, otherwise it goes. A quoted message whose writer was erased carries nothing. `WireProtocol.Version` stays as it is.
- The rule itself does not change: the same levels, mutes and the same answer as the server's `NotificationPolicy`. A message that is applied a second time notifies once, as today.
- Finding 2: the toast opens the room the way a tapped push does. A room that is already open is brought on screen without touching the text in the composer. Where the room is not in the list yet, today's behaviour stays.
- Finding 3: first read in the Avalonia.Android package that is referenced when the shell is initialized and say so in the PR. The application id, the token source and the notification channel are set in `AndroidApplication.CustomizeAppBuilder`, before the shell starts, as the iOS head does; one source lives as long as the process and the activity creates none. What needs an activity stays there.

## Definition of done

- [ ] Finding 1: server test for quote of another member, of oneself, of an erased member, no quote; the SQL on PostgreSQL if any changed; wire round trip and goldens; mapping through the real session service; candidate raised for a quoted message that is not held, not raised when the quoted message is somebody else's, muted, or level none; the room open and in front.
- [ ] Finding 2: toast from Contacts, Me, the other conversation list, compact layout, room already open with text in the composer.
- [ ] Finding 3: whatever can be tested outside the head is; state that the head is compiled only in CI and that no phone tried it.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No migration, no extra query per receiver, no message text in anything new. Follow the `wire-and-handlers` skill for the files that change together.

## Verification

`Nx.Application.Tests` (with PostgreSQL), `Nx.Handlers` tests, the wire and parity tests, `Nx.UI.Tests`, `Nx.Architecture.Tests`, and a build of `app/Nx.Desktop` and `server/Nx.Host`.

## Out of scope

iOS with several accounts after an offline sign-out, two accounts of one organization on one device, clearing phone notifications once a room was read elsewhere, badges, desktop notifications for conversations assigned to others.
