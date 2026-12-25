# 614 — a file carries its mentions, a full disk stops no transfer, and a refused quote says so

- **Type:** fix
- **Scope:** client (composer, transfers)
- **Depends on:** none
- **Declared paths:**
  - `ui/Nx.UI.ViewModels/Workspace/Composer/**`
  - `ui/Nx.UI.ViewModels/Workspace/Timeline/OutgoingMessageSending.cs`
  - `ui/Nx.UI.Core/Abstractions/IRoomManagementWorkspaceSession.cs`
  - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs`
  - `app/Nx.Shell/Services/Composer/AttachmentSessionService.cs`
  - `app/Nx.Shell/Services/Rooms/RoomManagementSessionService.cs`
  - `app/Nx.Shell/Services/Session/SocketWorkspaceSession.Management.cs`
  - `app/Nx.Shell/Services/Storage/**`
  - `ui/Nx.UI.Storage/MediaDiskCache.cs`
  - `ui/Nx.UI.Components/Views/Composer/**` (only if the composer has no place for the reason)
  - `ui/Nx.UI.Core/Resources/Strings.resx`, `Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
  - `tests/app/**`

## Findings (read on `origin/master` 9ced957b; nothing was reproduced)

1. **Mentions are lost when the message carries a file.** `ComposerSender` puts `MentionIds`/`MentionAll` on the first file, `OutgoingMessageSending` calls `SendAttachmentMessageAsync`/`RepeatAttachmentMessageAsync` without them, and `AttachmentSessionService.SendAsync` sends `mentionIds: null, mentionAll: false`. Nobody mentioned is told. A reply in a group inserts `@Name` by itself, so replies with a file are hit too. The server accepts mentions together with an attachment.
2. **A cache that cannot be written fails the transfer.** `SidecarStorageHttpClient` awaits `Cache.WriteAsync` after a finished upload and after a finished download, and `MediaDiskCache.WriteAsync` rethrows I/O errors. On a full data drive an upload that arrived is never completed (`CompleteObjectUploadAsync` is not reached), "send again" fails the same way, and a finished download is thrown away and reported as "no connection" (`AttachmentFetch`).
3. **A quote with a file in a customer conversation fails without a word.** `AttachmentSessionService.SendToCustomerAsync` refuses the pair before the upload (intended, `ChannelRoom_WithQuote_FailsWithoutNetworkCall`), but `MessageComposerViewModel.CanSend` lets it through: the input is cleared and the row is a permanent failure with no reason.

## Decided

- Both session methods take the mentions, required and not optional, and they reach `SendMessageAsync`, also when a kept message is sent again after a restart. The row returned by the send names the same mentions as the pending row, so the highlight does not flicker away until the push arrives. The following files of the same send carry none, as today. Mentions of members of a customer group stay out of a message with a file, as today.
- The media cache is best effort: an I/O or access error while writing it never changes the result of an upload or download. A cancellation still cancels. Decide in one place, not at every caller, and leave no partial file behind.
- Quote plus file in a customer conversation: sending is blocked while both are there, the input stays, and the composer shows the reason where it shows its other reasons, in both languages. Removing either one allows sending again. Internal rooms and internal notes are not affected. The refusal in the service stays.

## Definition of done

- [ ] `@Name`, `@all` and a group reply, each with a file: tests from the composer down to the packet that is sent; with two files only the first carries them; sent again from the store; caption-less file.
- [ ] Upload and download with a cache directory that cannot be written: the upload is completed and the message sent, the download returns the bytes; a cancelled transfer still throws. Tests go through `SidecarStorageHttpClient` and one through the transfer service.
- [ ] Quote plus file: blocked with the text for a customer conversation whatever was added first (file by picker, paste, drop; quote afterwards), free again after either is removed, never blocked in an internal room; a headless test sees the reason.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No wire or server change. No file name, message text or member name in logs.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests`, plus a build of `app/Nx.Desktop`.

## Out of scope

Sending a quote and a file together to a customer, order of "send again", the preview of BMP files. Prompt 615 changes how pictures are shown and stays out of these files.
