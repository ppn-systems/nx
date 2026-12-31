# 796 — A message can lose its file and keep its text

> **Type:** feat
> **Scope:** `chat`
> **Depends on:** none. Parallel: 753 (migration 0068, customers' side), 797 (migration 0070, storage), 795 (texts), 762 and 764 (merging; they change rows and sessions of the client).
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0069_*.sql`, `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Domain/Chat/**`, `server/Nx.Abstractions/**/Chat/**`, `server/Nx.Application/Chat/**`, `server/Nx.Handlers/Chat/**`
> - `contracts/Nx.Contracts.Chat/**`, `socket/Nx.Socket/Chat/**`, `socket/Nx.Socket.Sessions/**`
> - `app/Nx.Shell/Services/**`, `ui/Nx.UI.Core/**`, `ui/Nx.UI.Storage/**`, `ui/Nx.UI.ViewModels/**`, `ui/Nx.UI.Components/**`, `ui/Nx.UI.Showcase/**`
> - `tests/**`, and the server's test doubles where they live

## Context

The owner decided on 2026-12-31 that administrators get a library in the portal ("Thư viện tệp"): first pictures, then, later the same day, **every file kept in the object storage**, with who, when and where, and deleting them to free storage. He was asked about 1-1 messages and chose to include them. This text replaces the first version of this prompt, which spoke of pictures only. D12 in `AGENTS.md` is amended by 795 to:

> never shows the text of a message or a conversation, with one exception to showing its content: the file library, where whoever the owner grants it sees every file the organization keeps in its storage (pictures, videos and documents of channels, of 1-1 messages and of conversations with customers, profile pictures and logos), with who, when and where, and with a second right deletes those of messages; never the text beside a file; every list, every link given out and every deletion is audited (amended 2026-12-31)

This prompt gives the message the state "an administrator removed the file" and teaches the app to show it. Nothing sets it yet; 798 does.

## Findings

Read at `d07f8a00`; check each against master.

- `message` holds the attachment in its own columns (`0001_baseline.sql:294-329`). Recall is not the right state: it takes the caption too and reads as recalled by the author.
- A script runs in one transaction (`SqlMigrationRunner.cs`), and `ADD COLUMN` holds its lock until the end: this script holds columns only, no index. 797 has the indexes.
- The room list does not use `MessageWire`: it has `RoomSummaryWire.LastMessageAttachment` (`Rooms/RoomSummaryWire.cs:138`), filled by `RoomTimelineSql.cs:137-140`. The device withdraws an old preview only for a recalled or edited message (`StoredRoomPreview.cs:39`).
- `MessageSearchSql.cs` has two column lists of its own that the same mapper reads (:17-18, :44-45).
- `MessageMutationPolicy.DecideEdit` (:50-57) refuses an edit only while an attachment is there (`PostgresMessageMutationStore.cs:289`), and the app offers it by `MessageActionPolicy.cs:23-32`. So a caption would become editable once its picture is gone.
- The name of a file can stand as generated text: `MessageEntryViewModel.cs:632-642` also hides text that ends in `(<file name>)`, only while there is an attachment (:240-243).
- The client drops things on recall in `RoomTimelines.IsOver` and `HasEnded` (:56-64), `NoteRecalled` (:67), `RoomSessionEvents.cs:128`, `MessageTimelineViewModel.cs:205-213`; an open viewer whose row is not held goes through `RoomPhotoViewerAdapter.cs:280-288`.
- `MediaDiskCache` keeps an encrypted file up to 90 idle days (:30); a download in flight writes it after a removal (`SidecarStorageHttpClient.cs:144`). A short sync drops rows the client never hears of again.

## Decided

1. Migration **0069**: `message.attachment_removed_at timestamptz NULL`, `message.attachment_removed_by uuid NULL`.
2. `MessageWire` gets one flag, last in order, and the room list a value of its last-attachment kind. Who removed it is not sent.
3. It holds for every kind of file: picture, video, voice, document. The app shows "Ảnh đã được quản trị viên xóa" / "Picture removed by an administrator" for a picture and "Tệp đã được quản trị viên xóa" / "File removed by an administrator" for the rest (the columns or the flag keep enough to tell them apart) in the message, in a quote, in the room list, in search hits and in place of an open viewer. The text, reactions and replies stay. Generated text (both forms) is not shown.
4. Such a message cannot be edited, on the server and in the app. It can be recalled, answered and quoted; it cannot be forwarded with its file.
5. The device removes its stored file when it learns of the removal, and on recall if it does not yet. A download in flight does not bring it back. Rows a short sync drops lose their files too, unless another held row uses the same file.
6. A member's export says that a file was removed by an administrator and when.
7. An ordinary message that never had a file looks as before.

## Tasks

1. Server: migration, read paths, policy, mapper, search, room list, export. Follow `wire-and-handlers` for the golden files and `postgres-and-tenancy` for the files pinned to the migration set. `DataSubjectSql.Export.cs` is approved.
2. App: model, local store (kept across a restart), views, cache.
3. Tests, for a picture and for a document: text with a removed file; file only, in row, quote, room list and stored preview; edit refused on both sides; an open viewer on a row that is not held; a search hit; the race of a download and a removal; a dropped row; the flag after a restart; an ordinary message unchanged; two organizations.

## Constraints

- D9, D13, D17. No name, text or file name in logs. The wire version stays 1; say in the PR that Host, app and portal must go out together.
- A method named Delete, Clear, Wipe or Purge on the disk cache is refused by `MediaDiskCacheEvictionTests`.
- Run `Nx.UI.Tests` in parts.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Every test of task 3 exists and fails when its rule is reverted.
- [ ] Pictures of the message, quote, room list and viewer in both languages, light and dark, invented data only.

## Verification

Build and test the projects of `tests/contracts`, `tests/server`, `tests/socket` and `tests/app` that cover the change, one after another, then:

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- The administrator's list and deletion (797, 798), conversations with customers (803).
