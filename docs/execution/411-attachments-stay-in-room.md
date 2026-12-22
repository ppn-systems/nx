# 411 — Pending attachments stay in the room they were added to

> **Type:** fix
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`: only where a room is left or opened
> - `tests/app/Nx.UI.Tests/**`

## Findings

- Verified: `MessageComposerViewModel.PendingAttachments` is one list for the whole workspace. Leaving a room saves its text, quote and mode in `RoomDraftStore`, opening one restores them, and neither touches the attachments. A file added in an internal room is still in the tray after a customer conversation is opened, and `SendMessageAsync` sends it to the customer.
- Verified: `ComposerAttachmentPolicy.RefusalKey` runs only when a file is added. A file carried into an omnichannel room was never checked against that channel.
- Verified: `PickAndStageAsync`, `PickAndSendFolderAsync`, `TryPasteMediaFromClipboardAsync` and the screen capture await something and then add to whatever room is open by then. A folder takes long to pack, so a change of room in between is likely.
- Verified: `SendMessageAsync` reads the room once at the start and is right in this respect.
- Verified: `LeaveActiveRoom` calls `_session.SendTypingAsync` directly and drops the task, with the token of the room change. Everything else goes through `_room.Presence.SendTyping`, which swallows failures of this best-effort signal. A failure here is never observed, and it uses `_room.ActiveRoomId` instead of the room the signal was sent for.

## Tasks

1. An attachment belongs to the room in which the user started to add it. After a change of room the tray shows only the attachments of the open room; on return they are there again. They live in memory only, also when drafts are saved to disk.
2. A pick, a paste, a folder or a capture that ends after a change of room lands in the room where it began, and is checked against the rules of that room. When that room is gone, drop it.
3. When the preference that keeps drafts is off, leaving a room drops its attachments, as it drops the text.
4. Everything the store keeps for a room ends with the room (left, removed, sign-out, workspace disposed). Check who releases the bytes of a picked file today.
5. Send the stop of typing the same way as every other typing signal and for the room it belongs to.

## Constraints

- No change of what a user sees while staying in one room. No new text.
- No bytes, paths or names of attachments in the local database or in a log.
- Prompt 387 changes `MessageComposerViewModel.cs` and `WorkspaceViewModel.cs` in a pull request that merges soon: keep the change in these files small and merge `master` before you open yours.

## Definition of done

- [ ] Tests: internal room to customer conversation and back; two rooms with different files; a pick, a folder and a capture that end after the change; a file the other channel refuses; the preference off; a removed room. Each fails on `master` or without its part.
- [ ] A test sends in the second room and asserts that no attachment call is made for it.
- [ ] A test shows that a failing typing signal on leaving a room is handled and names the right room.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Splitting `MessageComposerViewModel` (a later prompt), and what the server accepts.
