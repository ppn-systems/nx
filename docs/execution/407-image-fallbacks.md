# 407 — Images that cannot be shown, and images removed from the device

> **Type:** fix
> **Scope:** ui
> **Depends on:** 403 (PR #530), 395 (PR #523) and 399 (PR #528); start from a `master` that holds them
> **Declared paths:**
> - `ui/Nx.UI.Storage/MediaDiskCache.cs`, `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore*.cs`: only `WorkerThreadId`
> - `ui/Nx.UI.ViewModels/Workspace/{Composer,Timeline,SharedMedia}/**`: only the image preview state and `MessageMediaHydrator`
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml*`, `ui/Nx.UI.Components/Views/{ConversationTimelineView,ConversationDetailsView}.axaml`: only the visibility of an image and its placeholder
> - `tests/app/Nx.UI.Tests/**`: only tests of the above and of the local store migration

## Findings

- Verified (review of PR #524): the cache remembers that a file is present. If the file was removed from outside and automatic media download is off, `MessageMediaHydrator` starts a disk load, gets nothing and adds the object to `_failedObjects`. The image then stays empty for the life of the hydrator, also after a click downloaded the file again.
- Verified (same review): `TryReadAsync` sets the remembered answer without a condition, so a "not there" can overwrite the "there" of a write that finished in between. With automatic download off nothing reads that object again.
- Verified (same review): no migration test starts from schema version 2, which installed clients have. `SqliteLocalWorkspaceStore.WorkerThreadId` is public and only a test uses it.
- Verified (review of PR #530): an image whose bytes cannot be decoded is now sent instead of dropped. `HasThumbnail` and `ShowRenderedImagePreview` only ask whether bytes exist, so the composer and the timeline show an empty tile instead of a file entry.

## Tasks

1. A disk-only load that finds nothing is not a failure of the object: a later download shows the image. A failed download still does not repeat in a loop.
2. A "not there" from a read never replaces the answer of a write that finished later.
3. An image that cannot be decoded shows as a file with name and size in the composer, the timeline and the shared media list, and can be opened or saved like a file. Do not decode a picture a second time only to find that out, and not on the UI thread.
4. Add the migration test from version 2 with a saved path that must survive. Remove `WorkerThreadId` if the test can prove the worker thread another way.

## Constraints

- No new text unless an existing one does not fit; then both languages.
- No full decode of an image for each rebuild of the timeline.

## Definition of done

- [ ] A test for each of the four tasks; each fails without its change.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The file picker itself (403) and the reuse of timeline rows (395).
