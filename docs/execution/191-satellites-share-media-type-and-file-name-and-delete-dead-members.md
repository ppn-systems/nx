# 191 — Share the rehoster type check and default file names in Nx.Satellites.Media, delete the dead Graph error fields and test leftovers

> **Coordinator decisions (binding):**
> - Leave Sidecar's S3 client config and the rehosters' StorageObjectRecord creation as they are.
> - Prompt 183 is merged on master; merge origin/master first. 191 and 192 run in parallel; stay out of each other's files and out of 182 (chat reactions/mentions) and 185 (system roles).
> - Never raise a budget; never weaken signature checks or secret handling; never write the abbreviation "Org".


> **Type:** refactor
> **Scope:** `satellites/Nx.Satellites.Media`, `satellites/Nx.Connector.Zalo/Media`, `satellites/Nx.Connector.Messenger/{Media,Graph}`, `tests/satellites/*` (rehoster, media-lib and Graph tests), `tests/server/Nx.Server.TestDoubles/InMemoryStoredObjectWriter.cs`. Behaviour-preserving: no wire, contract, migration, deploy or log-output change.
> **Depends on:** none. Runs in parallel with 192 (disjoint paths), 182, 183 and 185 (this prompt declares none of their files, see "Not declared").
> **Branch:** `refactor/191-satellites-share-media-type-and-file-name-and-delete-dead-members`
> **Declared paths:**
> - `satellites/Nx.Satellites.Media/MediaFileName.cs`
> - `satellites/Nx.Satellites.Media/MediaSniffer.cs`
> - `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs`
> - `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs`
> - `satellites/Nx.Connector.Messenger/Graph/MessengerSendModels.cs`
> - `tests/satellites/Nx.Satellites.Media.Tests/MediaFileNameTests.cs` (new, moved from the Messenger test project)
> - `tests/satellites/Nx.Satellites.Media.Tests/MediaSnifferTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MediaFileNameTests.cs` (deleted by the move)
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaRehosterTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaKindTests.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryStoredObjectWriter.cs`
> - `docs/execution/191-satellites-share-media-type-and-file-name-and-delete-dead-members.md`
>
> Not declared, do not edit (owned by running prompts or other slices): `satellites/Nx.Connector.*/Outbound/**` and their tests (183), `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs` (183), `tests/server/Nx.Server.TestDoubles/InMemoryChatStore*.cs` (182), `server/Nx.Domain/Identity/**` (185), `**/*Options.cs`, `**/Program.cs`, `**/Runtime/**`, `**/Internal/Logging.cs`, `Nx.sln`, every `*.slnx`, `*.csproj`, `deploy/**`, `.github/**`, `AGENTS.md` (prompt 192 owns the project/layout edits), `contracts/**`, golden manifest, `tests/architecture/**`.

## Context

The owner asked for a SOLID/SRP review with dead code deleted. Analyzers already fail the build on unused privates, so the survivors are duplicated pure helpers and unread DTO fields (earlier clean-ups: 113, 114, 115, 167, 173). `ZaloMediaRehoster` and `MessengerMediaRehoster` each carry a private copy of the "sniffed bytes must agree with the declared kind" check and of the default-file-name table although both connectors already reference `Nx.Satellites.Media`, whose job (prompt 173) is exactly the shared sniffer, blob store and file-name policy. The rehosters keep their own storage-record writing (it needs `Nx.Domain`/`Nx.Infrastructure`, which the zero-dependency satellite libraries must not reference: `LayerDependencyTests.cs:49-50,239-251`). Native AOT stays: the new members are plain static methods.

## Findings

- Verified: Messenger declared-type check `MatchesDeclaredType` ("image" -> `image/*`, "video" -> `video/*`, "audio" -> `audio/*` or `video/mp4`, "file" -> any) — `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs:131-139`; Zalo `Accepts` has the identical rules per `ZaloMediaKind` (`Image`/`Avatar` -> `image/`, `Video`, `Audio` incl. `video/mp4`, `Document` -> any) — `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs:144-152`.
- Verified: byte-identical default-name tables (13 content types -> `image.jpg`, `image.png`, `image.gif`, `image.webp`, `video.mp4`, `video.mov`, `video.webm`, `audio.m4a`, `audio.mp3`, `audio.ogg`/`audio.aac`/`audio.wav`, `file.pdf`, else `file.bin`) — `MessengerMediaRehoster.cs:141-157` and the tail of `ZaloMediaRehoster.SafeFileName` `ZaloMediaRehoster.cs:193-222`. `MediaFileName.Forced` (`satellites/Nx.Satellites.Media/MediaFileName.cs`) serves the *outbound* senders and has a different, smaller table (5 extensions); it must not change (prompt 183 calls it from both senders).
- Verified: `GraphErrorBody.Message`, `.Type` and `.FbTraceId` are never read — the only consumer reads `error?.Code` and `error?.ErrorSubcode` (`satellites/Nx.Connector.Messenger/Graph/MessengerGraphClient.cs:118-120`); `git grep -nw FbTraceId` over `satellites tests` hits the declaration (`Graph/MessengerSendModels.cs:86`) and one JSON literal in `tests/satellites/Nx.Connector.Messenger.Tests/FakeGraphHandler.cs:42` (an unknown JSON property is ignored by the source-generated context). Keeping provider error text out of memory is also a privacy property (provider bodies never reach logs).
- Verified: `MediaFileNameTests` tests `Nx.Satellites.Media.MediaFileName` but lives in `tests/satellites/Nx.Connector.Messenger.Tests/MediaFileNameTests.cs` (namespace `Nx.Connector.Messenger.Tests`); `Nx.Satellites.Media.Tests` has no test of it and already grants `InternalsVisibleTo` (`Nx.Satellites.Media.csproj:11`).
- Verified: `InMemoryStoredObjectWriter.PresignSucceeds` (`tests/server/Nx.Server.TestDoubles/InMemoryStoredObjectWriter.cs:23,60`) is set by no test: `git grep -nw PresignSucceeds origin/master -- tests server` prints only those two lines.
- Suspected (confirm with `git grep` before acting, drop the item if refuted): `InMemoryOmnichannelStore.PeekMaterial` and `RecordedAudit`-related accessors are unused in tests. They sit in a file prompt 183 edits, so they are **not** touched here; report them in the PR body.
- Verified, kept: `ZaloMediaRehoster` per-process download gate and per-kind caps, Messenger's `DbException` catch (Zalo has no equivalent), `ClaimLease`, `PushPayloadBuilder.AllowedKeys` (see prompt 115 table).

## Tasks

1. `satellites/Nx.Satellites.Media/MediaSniffer.cs` (or a new `MediaFamily` enum in the same file, keep it in this file): add `public enum MediaFamily { Image, Video, Audio, Any }` and `public static bool IsAcceptable(string sniffedContentType, MediaFamily family)` with the exact rules above (`Audio` accepts `audio/` prefix and `video/mp4`; `Any` returns `true`; ordinal prefix comparison). Add XML docs; no `var`, `this.` where instance (static here).
2. `satellites/Nx.Satellites.Media/MediaFileName.cs`: add `public static string DefaultFor(string contentType)` with the 13-row table, unchanged `Forced`/`Sanitise`.
3. `MessengerMediaRehoster.cs`: delete `MatchesDeclaredType` and `FileNameFor`; map the provider type to `MediaFamily` in one `switch` (`"image"` -> `Image`, `"video"` -> `Video`, `"audio"` -> `Audio`, `"file"` -> `Any`) and call `MediaSniffer.IsAcceptable` / `MediaFileName.DefaultFor`. `IsDownloadableType` keeps its signature and result.
4. `ZaloMediaRehoster.cs`: delete `Accepts` and the content-type switch in `SafeFileName`; `Accepts` becomes a call to `MediaSniffer.IsAcceptable` with `MediaFamily` derived from `ZaloMediaKind` (`Image`/`Avatar` -> `Image`, `Video`, `Audio`, `Document` -> `Any`); `SafeFileName` keeps the `Path.GetFileName` + `StorageDomainPolicy.MaxFileNameLength` truncation and falls back to `MediaFileName.DefaultFor(contentType)`.
5. `Graph/MessengerSendModels.cs`: delete `GraphErrorBody.Message`, `.Type`, `.FbTraceId` (keep `Code`, `ErrorSubcode`). Do not touch `GraphSendRequest.MessagingType`, `GraphAttachmentPayload.IsReusable` (serialized wire fields).
6. Tests: add `MediaFamily`/`IsAcceptable` theory to `tests/satellites/Nx.Satellites.Media.Tests/MediaSnifferTests.cs` (method `IsAcceptable_MatchesFamilyRules`, rows: `image/png`+`Image` true, `video/mp4`+`Image` false, `video/mp4`+`Audio` true, `audio/ogg`+`Video` false, `application/octet-stream`+`Any` true); add `DefaultFor_MapsEveryKnownType_AndOctetStreamToFileBin` (13 rows) to the moved `MediaFileNameTests`; move `MediaFileNameTests.cs` (git mv, namespace `Nx.Satellites.Media.Tests`) out of `Nx.Connector.Messenger.Tests`. Existing `MessengerMediaRehosterTests` (`image.jpg`, `file.bin`, type-mismatch cases) and `ZaloMediaKindTests` stay unchanged and must still pass; edit them only if a signature they use moved.
7. `tests/server/Nx.Server.TestDoubles/InMemoryStoredObjectWriter.cs`: delete `PresignSucceeds` and make the presign line return the URL unconditionally; confirm with `git grep -nw PresignSucceeds -- tests server` printing 0 lines afterwards.

## Constraints

- `csharp-aot`, `do-not-do`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx` type prefix, source-generated JSON only, no reflection. `Nx.Satellites.Media` keeps zero project references and only the `AWSSDK.S3` package (`SatelliteMediaLibrary_ReferencesOnlyTheS3Package`).
- Wrong fix 1: moving `StoreAsync`/`StorageObjectRecord` building into `Nx.Satellites.Media` — it needs `Nx.Domain`; the architecture test forbids it. Wrong fix 2: changing `MediaFileName.Forced` or its 5-row table to share with `DefaultFor` — prompt 183 and `MediaFileNameTests` pin its output. Wrong fix 3: loosening the type check (for example accepting `application/octet-stream` for images) — the sniffed type is the only trust boundary against a lying provider (`omnichannel`).
- Do not weaken download/SSRF guards, signature checks or secret handling; do not log provider URLs, file names, bytes or error text.
- Stay strictly inside `Declared paths`; any other needed edit is a blocker issue.

## Definition of done

- [ ] `MediaSniffer.IsAcceptable("video/mp4", MediaFamily.Audio)` returns `true` and `("video/mp4", MediaFamily.Image)` returns `false`; test `MediaSnifferTests.IsAcceptable_MatchesFamilyRules` passes.
- [ ] `MediaFileName.DefaultFor("audio/mp4")` returns `"audio.m4a"` and `DefaultFor("text/html")` returns `"file.bin"`; `MediaFileName.Forced("a.jpg", "image/png")` still returns `"a.png"`.
- [ ] `git grep -nE "MatchesDeclaredType|FileNameFor|private static bool Accepts" -- satellites` prints 0 lines; `git grep -nwE "FbTraceId" -- satellites` prints 0 lines; `git grep -nw PresignSucceeds -- tests server` prints 0 lines.
- [ ] `MessengerMediaRehosterTests` (declared `image` + HTML bytes returns `MediaDownloadFailure.TypeMismatch`, `result.Attachment.FileName == "image.jpg"`) and the 18 `ZaloMediaKindTests` pass unchanged.
- [ ] `tests/satellites/Nx.Connector.Messenger.Tests/MediaFileNameTests.cs` no longer exists and `tests/satellites/Nx.Satellites.Media.Tests/MediaFileNameTests.cs` passes with the same assertions.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Satellites.Media/Nx.Satellites.Media.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet test tests/satellites/Nx.Satellites.Media.Tests/Nx.Satellites.Media.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(`Nx.Sidecar.Tests` references `Nx.Server.TestDoubles`, so it proves the test-double edit; the Zalo and Messenger test projects need Docker for their integration tests — if Docker is unavailable, run them with the repository's usual filter and say so in the PR body.)

## Out of scope

- Sharing `StoreAsync`/`StorageObjectRecord` creation, the per-account pump, the periodic sweep and the environment readers (prompt 192 and the owner decision there).
- Test-fixture consolidation of `FakeMedia.cs`, `ScriptedHandler`, `HangingHandler`, `TestData` duplicated in `Nx.Connector.{Zalo,Messenger}.Tests`/`Nx.Satellites.Http.Tests` (they sit beside files prompt 183 edits; do after 183 merges).
- Any change to `MessengerOutboundSender`, `ZaloOutboundSender`, outbound attachment handling, `MediaFileName.Forced`, packets, contracts or `WireProtocol.Version`.
