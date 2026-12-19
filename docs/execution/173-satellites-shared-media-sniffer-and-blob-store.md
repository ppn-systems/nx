# 173 — Share the media sniffer and the S3 blob store between the Zalo and Messenger connectors

> **Coordinator decisions (binding):**
> - **D1–D7 are accepted as written.**
>   - Create a new `satellites/Nx.Satellites.Media` with the single package `AWSSDK.S3`.
>   - `Nx.Satellites.Http` stays untouched.
>   - Behaviour stays identical per connector: Zalo keeps the image-only sniffer. Widening Zalo to video, audio and PDF is a separate follow-up.
> - **AOT:** if `AWSSDK.S3` causes AOT or trim warnings in the new library, open a `blocked` issue. Never suppress them.
> - **Approved extras:**
>   - the connector csproj files;
>   - the Dockerfiles' COPY-before-restore lines;
>   - `Nx.sln` and the slnx files;
>   - the CI satellites shard count;
>   - registering the new name in the architecture tests (`Nx.Architecture.Tests.csproj` ProjectReference included).
>   Raise no budget.
> - **Merging:** start from origin/master now, merge origin/master often and never rebase.


> **Coordinator decisions (binding):**
> - **D1 — New library, Http stays untouched.** The shared code goes into a new satellite library `satellites/Nx.Satellites.Media` (assembly and root namespace `Nx.Satellites.Media`). `Nx.Satellites.Http` is NOT extended or renamed: its name is correct for what it holds (HTTP guard) and `SatelliteHttpLibrary_ReferencesNoProjectsOrPackages` keeps its zero-package rule. The S3 store needs `AWSSDK.S3`, which would break that rule, so S3 must live in a different project. The sniffer moves with the store (one media concern, one library) instead of into `Http`. The name contains neither `Core` nor `Admin`. `Nx.Satellites.Media` may reference no project and exactly one package, `AWSSDK.S3`.
> - **D2 — Behaviour is identical per connector, so two sniff entry points.** The two `MediaSniffer` copies are not equivalent: Zalo recognises only JPEG/PNG/GIF/WebP and returns `application/octet-stream` for everything else, Messenger also recognises MP4, QuickTime, WebM, MP3, M4A, Ogg, WAV and PDF. Making Zalo use the Messenger sniffer would change the stored `content_type` of Zalo video/audio/PDF from `application/octet-stream` to `video/mp4` etc. That is a product change, not a refactor, so it is NOT done here. The shared `MediaSniffer` exposes `SniffContentType` (the full Messenger table, used by Messenger) and `SniffImageContentType` (the four image types only, byte-for-byte the old Zalo logic, used by Zalo). `TryGetDimensions` is identical in both copies and exists once.
> - **D3 — Object key naming is not duplicated and stays where it is.** Both rehosters already call `StorageDomainPolicy.BuildObjectKey(organizationId, StorageObjectPurpose.OmniMedia, objectId)` (`server/Nx.Domain`). The library does not build keys, does not reference `Nx.Domain`, and no key layout changes (`<org:N>/omni-media/<id:N>`).
> - **D4 — S3 settings become one shared type; env parsing stays per connector.** The seven S3 fields duplicated in both options classes (`Bucket`, `Endpoint`, `Region`, `AccessKey`, `SecretKey`, `ForcePathStyle`, `ServerSideEncryption`) are the constructor input of `S3MediaBlobStore`. They move into `public sealed record S3BlobStoreSettings` in the library. `ZaloMediaOptions` / `MessengerMediaOptions` keep their existing public properties and `Load(...)` (so env var names, error messages, exception types and the options tests do not change) and gain one `internal S3BlobStoreSettings ToS3Settings()` mapping each. Merging the two `Load` methods is NOT done (they throw connector-specific exception types).
> - **D5 — Visibility.** `IMediaBlobStore`, `MediaStorageException`, `S3MediaBlobStore`, `S3BlobStoreSettings`, `MediaSniffer` become `public` (cross-assembly) with XML docs; behaviour and member signatures are otherwise unchanged. `InternalsVisibleTo` is added only for `Nx.Satellites.Media.Tests`.
> - **D6 — Tests move, never shrink.** `MediaSnifferTests` (Messenger) and `S3MediaBlobStoreIntegrationTests` + `SeaweedS3Fixture` (Zalo) move to a new `Nx.Satellites.Media.Tests` project with the same cases and assertions (the only edit is the settings type in the integration test). Zalo gains sniffer tests for `SniffImageContentType`. No `[Fact]`/`[Theory]` row is deleted; no `Skip`; the `Category=Integration` trait stays.
> - **D7 — Out of scope, confirmed duplicates left alone:** the two rehosters (different type matching, file naming and failure policy), the two options `Load` methods and `Zalo` outbound media code.
> - Merge origin/master often and never rebase.

> **Type:** refactor
> **Scope:** `satellites/Nx.Satellites.Media` (new shared library), `satellites/Nx.Connector.Messenger`, `satellites/Nx.Connector.Zalo`
> **Depends on:** 167 (merged as #229, created `Nx.Satellites.Http`; this prompt follows its registration pattern). No open prompt (168–172) touches these paths.
> **Declared paths:**
> - `satellites/Nx.Satellites.Media/Nx.Satellites.Media.csproj` (new)
> - `satellites/Nx.Satellites.Media/MediaSniffer.cs` (new)
> - `satellites/Nx.Satellites.Media/IMediaBlobStore.cs` (new; holds `IMediaBlobStore` and `MediaStorageException`)
> - `satellites/Nx.Satellites.Media/S3BlobStoreSettings.cs` (new)
> - `satellites/Nx.Satellites.Media/S3MediaBlobStore.cs` (new)
> - `satellites/Nx.Connector.Messenger/Media/MediaSniffer.cs` (delete)
> - `satellites/Nx.Connector.Messenger/Media/IMediaBlobStore.cs` (delete)
> - `satellites/Nx.Connector.Messenger/Media/S3MediaBlobStore.cs` (delete)
> - `satellites/Nx.Connector.Messenger/Media/MessengerMediaOptions.cs`
> - `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs`
> - `satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj`
> - `satellites/Nx.Connector.Messenger/Program.cs`
> - `satellites/Nx.Connector.Zalo/Media/MediaSniffer.cs` (delete)
> - `satellites/Nx.Connector.Zalo/Media/IMediaBlobStore.cs` (delete)
> - `satellites/Nx.Connector.Zalo/Media/S3MediaBlobStore.cs` (delete)
> - `satellites/Nx.Connector.Zalo/Media/ZaloMediaOptions.cs`
> - `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs`
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs`
> - `satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj`
> - `satellites/Nx.Connector.Zalo/Program.cs`
> - `satellites/Nx.Satellites.slnx`
> - `Nx.sln`
> - `tests/Nx.Tests.slnx`
> - `deploy/docker/connector-messenger.Dockerfile`
> - `deploy/docker/connector-zalo.Dockerfile`
> - `.github/workflows/ci.yml`
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`
> - `tests/satellites/Nx.Satellites.Media.Tests/Nx.Satellites.Media.Tests.csproj` (new)
> - `tests/satellites/Nx.Satellites.Media.Tests/MediaSnifferTests.cs` (new; moved from Messenger, plus image-only cases)
> - `tests/satellites/Nx.Satellites.Media.Tests/S3MediaBlobStoreIntegrationTests.cs` (new; moved from Zalo, includes `SeaweedS3Fixture`)
> - `tests/satellites/Nx.Satellites.Media.Tests/S3BlobStoreSettingsTests.cs` (new)
> - `tests/satellites/Nx.Satellites.Media.Tests/MediaTestBytes.cs` (new; minimal copy of the `MediaBytes.Png` fixture the integration test needs)
> - `tests/satellites/Nx.Connector.Messenger.Tests/MediaSnifferTests.cs` (delete)
> - `tests/satellites/Nx.Connector.Messenger.Tests/FakeMedia.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerInboundMediaProcessorTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaRehosterTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/S3MediaBlobStoreIntegrationTests.cs` (delete)
> - `tests/satellites/Nx.Connector.Zalo.Tests/FakeMedia.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaPipelineTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaGuardTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundSenderTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundTimeoutTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaSnifferSelectionTests.cs` (new)

## Context

Prompt 167 moved the outbound SSRF guard into `satellites/Nx.Satellites.Http` and explicitly left `MediaSniffer`, `IMediaBlobStore` and `S3MediaBlobStore` as a follow-up. They are still copy-pasted between `satellites/Nx.Connector.Messenger` and `satellites/Nx.Connector.Zalo`: two identical interface files, two `S3MediaBlobStore` files that differ only in namespace and the options type, and two `MediaSniffer` files that differ in coverage (91 vs 145 lines). AGENTS.md keeps connectors as isolated processes that may not reference each other, so the shared code goes into a third satellite library that both reference, registered in the architecture test like `Nx.Satellites.Http` was. The library cannot be `Nx.Satellites.Http` because that project is pinned by test to zero packages and the S3 store needs `AWSSDK.S3`. Observable behaviour (S3 request shape, object keys, stored content types, exception messages) must not change for either connector.

## Findings

- Verified: `IMediaBlobStore.cs` is identical in both connectors except the namespace line (27 lines each) — `satellites/Nx.Connector.Messenger/Media/IMediaBlobStore.cs:8`, `satellites/Nx.Connector.Zalo/Media/IMediaBlobStore.cs:8`.
- Verified: `S3MediaBlobStore.cs` is identical (118 lines each) except the namespace (line 12) and the constructor parameter type (`MessengerMediaOptions` vs `ZaloMediaOptions`, line 21); it only reads `Bucket`, `ServerSideEncryption`, `ForcePathStyle`, `Region`, `Endpoint`, `AccessKey`, `SecretKey` from the options — `satellites/Nx.Connector.Messenger/Media/S3MediaBlobStore.cs:21-37`, `satellites/Nx.Connector.Zalo/Media/S3MediaBlobStore.cs:21-37`.
- Verified: both options classes declare the same seven S3 properties with the same defaults (`Region = "us-east-1"`, `ForcePathStyle = true`) and read the same `NX_S3_*` variables; only the connector-specific variables, limits and exception types differ — `satellites/Nx.Connector.Messenger/Media/MessengerMediaOptions.cs:21-40,60-77`, `satellites/Nx.Connector.Zalo/Media/ZaloMediaOptions.cs:21-40,52-66`.
- Verified: the two `MediaSniffer` copies diverge. `TryGetDimensions`, `ClampDimension`, `JpegDimensions` and the `OctetStream` constant are identical. `SniffContentType` differs: JPEG and PNG branches are the same; GIF/WebP use equivalent checks written differently; Messenger additionally returns `audio/wav`, `video/quicktime`, `audio/mp4`, `video/mp4`, `video/webm`, `audio/ogg`, `audio/mpeg` (ID3 and frame sync `0xFFFx`) and `application/pdf` — `satellites/Nx.Connector.Messenger/Media/MediaSniffer.cs:17-90`, `satellites/Nx.Connector.Zalo/Media/MediaSniffer.cs:14-39`.
- Verified: Zalo stores whatever `SniffContentType` returns as the object `content_type` (`ContentType = download.ContentType`), so widening Zalo's sniffer would change persisted content types — `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs:86,100-103`. Messenger's rehoster also checks the sniffed type against the declared attachment type — `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs:77-83,125-133`.
- Verified: key naming is not duplicated. Both rehosters call the single `StorageDomainPolicy.BuildObjectKey(organizationId, StorageObjectPurpose.OmniMedia, objectId)` — `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs:86`, `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs:85`. The integration test pins the layout `^<org:N>/omni-media/<id:N>$` — `tests/satellites/Nx.Connector.Zalo.Tests/S3MediaBlobStoreIntegrationTests.cs:81`.
- Verified: `Program.cs` call sites that construct the types — `satellites/Nx.Connector.Messenger/Program.cs:112-116` (`new S3MediaBlobStore(mediaOptions)`, `MediaSniffer.SniffContentType`), `satellites/Nx.Connector.Zalo/Program.cs:94-96`. Zalo outbound also consumes `IMediaBlobStore` (`GetAsync` of re-hosted bytes) — `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs:55,71,277,327`. Other `MediaSniffer` uses are `TryGetDimensions` in the two rehosters.
- Verified: `satellites/Nx.Sidecar` has its own `AmazonS3Config` use for presigning (`satellites/Nx.Sidecar/Storage/AwsS3ObjectUrlPresigner.cs:59`) and the test projects build `AmazonS3Config` for verification only; presigning is a different concern and is NOT part of this prompt.
- Verified: only Messenger tests cover the sniffer (`tests/satellites/Nx.Connector.Messenger.Tests/MediaSnifferTests.cs`, 19 sample rows + 3 facts); Zalo has no sniffer test. The only S3 store test is Zalo's Docker-gated `S3MediaBlobStoreIntegrationTests` (2 tests, trait `Category=Integration`, includes `SeaweedS3Fixture`). Messenger has no S3 test.
- Verified: `LayerDependencyTests` registers each satellite in `s_allowedSatelliteReferences` (`Nx.Satellites.Http = []`, allowed for both connectors) and an unregistered satellite project fails `SatelliteProjects_StayIsolatedFromHostHandlersAndEachOther`; `PackageReferences_StayQuarantinedAndBanForbiddenPackages` does not quarantine `AWSSDK.S3` — `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:43-50,238-243,280-300`. `SatelliteHttpLibrary_ReferencesNoProjectsOrPackages` pins `Nx.Satellites.Http` to zero packages (`:238-243`), which is why S3 cannot go there.
- Verified: both connector Dockerfiles `COPY` every referenced csproj before `dotnet restore` and already copy `Nx.Satellites.Http` — `deploy/docker/connector-zalo.Dockerfile:15`. CI `satellites` shard says `expected: 4` and the aggregated step runs each test project explicitly with `@filterArgs` for those that carry integration tests — `.github/workflows/ci.yml:83-85,175-180`.
- Verified: `AWSSDK.S3` is already central in `Directory.Packages.props:43`, so `Directory.Packages.props` is unchanged. Both connectors already take `AWSSDK.S3` and publish AOT, so the package is AOT-publishable in this repo.
- Suspected: moving `<PackageReference Include="AWSSDK.S3" />` out of the connector csprojs is possible (they get it transitively) but the Zalo outbound/test code may reference `Amazon.*` types directly. Check with `grep -rn "using Amazon" satellites/Nx.Connector.Messenger satellites/Nx.Connector.Zalo`; remove the connector `PackageReference` only if there is no hit, otherwise leave it.
- Suspected: a trim/AOT analyzer warning could surface inside the new library from `AWSSDK.S3` (the connectors compile it with `EnableAotAnalyzer`/`EnableTrimAnalyzer`). Set the same two properties in the library csproj; if a warning is raised in library code that the connector build did not raise, stop and file a blocker issue instead of suppressing it.
- Suspected: none else. Before deleting anything, run `grep -rn "MediaSniffer\|IMediaBlobStore\|S3MediaBlobStore\|MediaStorageException" satellites tests` and confirm no file outside the Declared paths references the removed types; if one does, stop and file a blocker issue.

## Tasks

1. **Create the library** `satellites/Nx.Satellites.Media/Nx.Satellites.Media.csproj`: plain `Microsoft.NET.Sdk` class library (no `OutputType`, no `PublishAot`), `<IsPackable>false</IsPackable>`, `<EnableAotAnalyzer>true</EnableAotAnalyzer>`, `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, one `<PackageReference Include="AWSSDK.S3" />`, no `ProjectReference`, `<InternalsVisibleTo Include="Nx.Satellites.Media.Tests" />`. Root namespace `Nx.Satellites.Media`. No `Core`/`Admin` in the name (D1).
2. **Move the types** into the library, copying bodies verbatim from the Messenger files apart from the changes listed, with the 2-line PPN Systems Apache-2.0 header, explicit types, and an XML doc comment on every public type and member (`GenerateDocumentationFile` is on, so a missing one is CS1591):
   - `IMediaBlobStore.cs`: `public interface IMediaBlobStore` and `public sealed class MediaStorageException : System.IO.IOException` (same members, same constructor `(string message, Exception? inner = null)`, same doc text about never containing keys or file names).
   - `S3BlobStoreSettings.cs`: `public sealed record S3BlobStoreSettings(string Bucket, string AccessKey, string SecretKey, string? Endpoint = null, string Region = "us-east-1", bool ForcePathStyle = true, string? ServerSideEncryption = null)`. Override `ToString()` to return `nameof(S3BlobStoreSettings)` so secrets never print (record `ToString` would otherwise dump `SecretKey`).
   - `S3MediaBlobStore.cs`: `public sealed class S3MediaBlobStore : IMediaBlobStore, IDisposable`; constructor `S3MediaBlobStore(S3BlobStoreSettings settings)`; the body is the former constructor with `options.X` replaced by `settings.X`, same `AmazonS3Config`, same SSE lookup, same `PutObjectRequest` fields (`AutoCloseStream = false`, `DisablePayloadSigning = false`), same 16 KiB read loop, same `MediaStorageException` texts (`"Media upload failed."`, `"Media download failed."`, `"Media object is too large."`).
   - `MediaSniffer.cs`: `public static class MediaSniffer` with `public const string OctetStream`, `public static string SniffContentType(ReadOnlySpan<byte>)` (the full Messenger body, unchanged), `public static string SniffImageContentType(ReadOnlySpan<byte>)` (the Zalo `SniffContentType` body unchanged, including its explicit `'G','I','F','8'` check) and `public static (int Width, int Height) TryGetDimensions(ReadOnlySpan<byte>, string)` (unchanged). Do not refactor either sniff body into the other (D2). Do not change any magic-byte check.
3. **Wire Messenger:** in `Nx.Connector.Messenger.csproj` add `<ProjectReference Include="..\Nx.Satellites.Media\Nx.Satellites.Media.csproj" />` (keep the `Http` reference; keep the `AWSSDK.S3` package reference unless the Suspected check above shows nothing uses `Amazon.*`); delete `Media/MediaSniffer.cs`, `Media/IMediaBlobStore.cs`, `Media/S3MediaBlobStore.cs`; add `internal S3BlobStoreSettings ToS3Settings()` to `MessengerMediaOptions` (`new(Bucket, AccessKey, SecretKey, Endpoint, Region, ForcePathStyle, ServerSideEncryption)`); in `MessengerMediaRehoster.cs` add `using Nx.Satellites.Media;`; in `Program.cs` add the `using` and construct `new S3MediaBlobStore(mediaOptions.ToS3Settings())`. `MediaSniffer.SniffContentType` is passed to `GuardedMediaDownloader` unchanged.
4. **Wire Zalo:** same edits in `Nx.Connector.Zalo.csproj`, `ZaloMediaOptions.cs` (`ToS3Settings()`), `ZaloMediaRehoster.cs`, `Outbound/ZaloOutboundSender.cs` (`using Nx.Satellites.Media;`) and `Program.cs` (`new S3MediaBlobStore(s3.ToS3Settings())`). In `Program.cs` the downloader is built with `MediaSniffer.SniffImageContentType` (NOT `SniffContentType`) so Zalo's stored content types stay exactly as before (D2). Add a one-line comment at that argument stating why.
5. **Solutions and packaging:**
   - `satellites/Nx.Satellites.slnx`: add `<Project Path="Nx.Satellites.Media/Nx.Satellites.Media.csproj" />` in alphabetical position (after `Nx.FCM`, before `Nx.Satellites.Http`).
   - `Nx.sln`: add the project under the `satellites` solution folder with a new GUID and type `{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}`, nested like `Nx.Satellites.Http`, with all `Debug|Release` x `Any CPU` configuration lines copied from its sibling. Production projects only; the test project is not added to `Nx.sln`.
   - `tests/Nx.Tests.slnx`: add the library under `/satellites/` and the new test project under `/tests/satellites/`.
   - `Directory.Packages.props`: unchanged; say so in the PR description.
   - Both Dockerfiles: add `COPY satellites/Nx.Satellites.Media/Nx.Satellites.Media.csproj satellites/Nx.Satellites.Media/` next to the `Nx.Satellites.Http` `COPY`, before `dotnet restore`.
   - `.github/workflows/ci.yml`: add `tests/satellites/Nx.Satellites.Media.Tests/Nx.Satellites.Media.Tests.csproj` to the `satellites` shard `projects:` list, bump that shard's `expected: 4` to `5`, and add `dotnet test tests/satellites/Nx.Satellites.Media.Tests/Nx.Satellites.Media.Tests.csproj -c Release --no-build --verbosity minimal @filterArgs` to the test step (the project carries Docker-gated integration tests, like the Zalo project). The AOT publish matrix is unchanged (the library is published inside both connectors).
6. **Architecture tests** (`LayerDependencyTests.cs`): in `s_allowedSatelliteReferences` add `["Nx.Satellites.Media"] = []` and append `"Nx.Satellites.Media"` to the lists of `Nx.Connector.Zalo` and `Nx.Connector.Messenger` only (not `Nx.Sidecar`, not `Nx.FCM`). Register new names only; do not edit any other rule, list, threshold or numeric budget, and never raise one. Add `SatelliteMediaLibrary_ReferencesOnlyTheS3Package`: the discovered `Nx.Satellites.Media` project has zero `ProjectReferences` and `PackageReferences` equal to exactly `["AWSSDK.S3"]`. Leave `SatelliteHttpLibrary_ReferencesNoProjectsOrPackages` as is.
7. **Shared tests**, new project `tests/satellites/Nx.Satellites.Media.Tests/` (`IsTestProject` true; packages `Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio`, `AWSSDK.S3`, `Testcontainers` only; `ProjectReference` to `..\..\..\satellites\Nx.Satellites.Media\Nx.Satellites.Media.csproj`):
   - `MediaSnifferTests.cs`: move every case of the Messenger `MediaSnifferTests` (all `Samples` rows, `Sniff_RecognisesTheMagicBytes`, `Sniff_IgnoresDeclaredContentType`, the HTML and empty facts, and any dimension tests present) unchanged except the namespace/using. Add `SniffImage_RecognisesOnlyTheFourImageTypes`: a theory where JPEG, PNG, GIF89a and RIFF/WEBP rows return their image type and the MP4 (`ftyp isom`), QuickTime, WebM, MP3 (ID3), Ogg, WAV, PDF rows and `<html>` all return `application/octet-stream`; and `SniffImage_AgreesWithSniffOnImageBytes` asserting both entry points return the same value for the four image samples.
   - `S3MediaBlobStoreIntegrationTests.cs`: move the Zalo class and `SeaweedS3Fixture` unchanged except that the store is built with `new S3BlobStoreSettings(_bucket, AccessKey, SecretKey, this.Endpoint, ForcePathStyle: true)`; keep both tests, the `Category=Integration` trait, the key regex assertion and `ThrowsAsync<MediaStorageException>` assertions. The key is built with `StorageDomainPolicy.BuildObjectKey`; if the test project would then need `Nx.Domain`, instead assert on a literal key of the same shape (`$"{org:N}/omni-media/{id:N}"` built from two `Guid.NewGuid()` values) and keep the regex; do not add a project reference to `server/` from the library test project.
   - `MediaTestBytes.cs`: minimal PNG byte array used by the integration test (copy the bytes of `MediaBytes.Png` from `tests/satellites/Nx.Connector.Zalo.Tests/FakeMedia.cs`).
   - `S3BlobStoreSettingsTests.cs` (add to Declared paths as `tests/satellites/Nx.Satellites.Media.Tests/S3BlobStoreSettingsTests.cs`, new): `S3BlobStoreSettings_ToString_HidesSecrets` builds settings with access key `AKIA-TEST` and secret `SECRET-TEST` and asserts `ToString()` equals `"S3BlobStoreSettings"`.
   - Delete the two moved originals in the connector test projects.
8. **Fix the connector tests to compile and keep their meaning:** in `tests/satellites/Nx.Connector.*.Tests/FakeMedia.cs` the `FakeBlobStore` now implements the library `IMediaBlobStore` (`using Nx.Satellites.Media;`); in `MessengerInboundMediaProcessorTests.cs`, `MessengerMediaRehosterTests.cs`, `ZaloMediaPipelineTests.cs`, `ZaloMediaGuardTests.cs`, `ZaloOutboundSenderTests.cs`, `ZaloOutboundTimeoutTests.cs` add the `using` (and, for Zalo tests that build a `GuardedMediaDownloader`, pass `MediaSniffer.SniffImageContentType` so the tests keep exercising Zalo's real wiring). No assertion changes. The test projects reach the library through their connector project reference; if the build proves an explicit `ProjectReference` is required in a test csproj, file a blocker issue instead of editing it ad hoc.
9. **Zalo selection tests**, new `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaSnifferSelectionTests.cs`: `Rehost_Mp4Bytes_AreStoredAsOctetStream` runs `ZaloMediaRehoster.RehostAvatarAsync`/`RehostAttachmentAsync` (use the existing `ZaloMediaPipelineTests` helper pattern) against an MP4 body (`ftyp isom` header) through a downloader built exactly as `Program.cs` builds it and asserts the stored object content type is `application/octet-stream` (pins D2: Zalo content types unchanged); `Rehost_PngBytes_AreStoredAsImagePng` asserts `image/png` and the key shape `^[0-9a-f]{32}/omni-media/[0-9a-f]{32}$`. If the helper cannot reproduce `Program.cs` wiring, build the downloader in the test with `MediaSniffer.SniffImageContentType` and say so in a comment.

## Constraints

- No behaviour change. Messenger: same sniffer, same S3 request shape, same exception texts and `IsTransient` handling. Zalo: same image-only sniffing, so content types stored for non-image bytes stay `application/octet-stream`. Object key layout is untouched (D3). Never widen Zalo's sniffer in this prompt, even though it looks like an obvious "while we are here" win (`omnichannel`, `testing`, `do-not-do`).
- No speculative contracts: no wire packets, no migration, no `AuditAction`, no new config keys or environment variables, no new options, no new failure codes. The only new public API is the relocation of existing members plus `S3BlobStoreSettings`, `ToS3Settings()` and `MediaSniffer.SniffImageContentType`.
- Naming: the project is `Nx.Satellites.Media`; no `Core`/`Admin` in any new project or type name and never prefix a type with `Nx` (`NoDeclaredTypes_UseForbiddenPrefixesOrLowercaseUiAcronym`).
- AOT discipline (`csharp-aot`): no reflection, no `Activator`, no `System.Linq.Expressions`, no new packages (only the already central `AWSSDK.S3`); 0 warnings with warnings-as-errors; 2-line PPN Systems Apache-2.0 header; explicit types (no `var`); `this.` on instance members except where the moved code uses `_fields` (move verbatim, do not restyle). The library must not log (satellite logging rule: `[LoggerMessage]` in each connector's `Internal/Logging.cs` only; `Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma` must stay green) and must not reference `server/` projects.
- Never raise or relax any numeric budget or threshold in `tests/architecture/**`; the only edits there are the registration entries and the one new test in Task 6.
- Plausible wrong fixes, rejected: (a) adding the S3 store to `Nx.Satellites.Http` — breaks its zero-package rule and the test that pins it; (b) renaming `Nx.Satellites.Http` to something broad such as `Nx.Satellites.Core` — forbidden name, and a rename would churn Dockerfiles, slnx, CI and the architecture tests for no benefit; (c) one connector referencing the other — violates satellite isolation; (d) making Zalo use the full Messenger sniffer to "unify" behaviour — silently changes persisted content types (D2); (e) moving key building into the library — would drag `Nx.Domain` into it and the key is already shared (D3); (f) merging the two rehosters or the two options `Load` methods (D7).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Do not create or edit `docs/execution/` files other than this one's status.

## Definition of done

- [ ] `satellites/Nx.Connector.Messenger/Media/{MediaSniffer,IMediaBlobStore,S3MediaBlobStore}.cs` and `satellites/Nx.Connector.Zalo/Media/{MediaSniffer,IMediaBlobStore,S3MediaBlobStore}.cs` no longer exist; `grep -rn "class S3MediaBlobStore\|class MediaSniffer\|interface IMediaBlobStore" satellites` matches only files under `satellites/Nx.Satellites.Media/`.
- [ ] `MediaSnifferTests` in `Nx.Satellites.Media.Tests` contains every sample row of the former Messenger test; `MediaSniffer.SniffContentType` returns `video/mp4` for an `ftyp isom` header and `application/pdf` for `%PDF-1.7`, while `MediaSniffer.SniffImageContentType` returns `application/octet-stream` for the same bytes (`SniffImage_RecognisesOnlyTheFourImageTypes`) and equals `SniffContentType` for JPEG/PNG/GIF/WebP (`SniffImage_AgreesWithSniffOnImageBytes`).
- [ ] `ZaloMediaSnifferSelectionTests.Rehost_Mp4Bytes_AreStoredAsOctetStream` passes (stored content type `application/octet-stream`) and `Rehost_PngBytes_AreStoredAsImagePng` passes (`image/png`, key matching `^[0-9a-f]{32}/omni-media/[0-9a-f]{32}$`).
- [ ] `S3MediaBlobStoreIntegrationTests.Upload_StoresTheObjectUnderTheExpectedKey_AndReadsItBack` and `Get_RefusesObjectsLargerThanTheCap_AndReportsMissingKeys` exist in `Nx.Satellites.Media.Tests` with the same assertions (content type `image/png`, key regex `^<org:N>/omni-media/<id:N>$`, `MediaStorageException` for the oversized and missing object) and the `Category=Integration` trait; they are run by CI, not locally (Docker needed).
- [ ] `S3BlobStoreSettings.ToString()` returns `"S3BlobStoreSettings"` and contains neither the access key nor the secret key (asserted by a unit test `S3BlobStoreSettings_ToString_HidesSecrets`); `MessengerMediaOptionsTests` and the Zalo options tests pass without edits.
- [ ] `LayerDependencyTests.SatelliteProjects_StayIsolatedFromHostHandlersAndEachOther` passes with `Nx.Satellites.Media` registered for exactly the two connectors, `SatelliteMediaLibrary_ReferencesOnlyTheS3Package` passes, `SatelliteHttpLibrary_ReferencesNoProjectsOrPackages` still passes unmodified, and `git diff origin/master -- tests/architecture` shows no changed number.
- [ ] `Nx.sln`, `satellites/Nx.Satellites.slnx` and `tests/Nx.Tests.slnx` each contain `Nx.Satellites.Media`; `Directory.Packages.props` is unmodified; both Dockerfiles contain the new `COPY ...Nx.Satellites.Media.csproj` line before `dotnet restore`; `ci.yml` satellite shard says `expected: 5` and lists the new test project.
- [ ] `dotnet publish` of both connectors exits `0` with `0 Warning(s), 0 Error(s)`; all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`. The Native AOT publishes and the Docker-gated S3 tests cannot be proved locally if no Docker or AOT toolchain is available: say so in the PR body and let CI be the evidence (`review-gates`).

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build satellites/Nx.Satellites.Media/Nx.Satellites.Media.csproj -c Release
dotnet publish satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
dotnet test tests/satellites/Nx.Satellites.Media.Tests/Nx.Satellites.Media.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/satellites/Nx.Satellites.Http.Tests/Nx.Satellites.Http.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Widening Zalo's sniffer to the Messenger table (a separate product decision: it changes stored Zalo content types).
- Merging `MessengerMediaRehoster` / `ZaloMediaRehoster`, their file-name helpers, or the two options `Load` methods and exception types.
- `satellites/Nx.Sidecar` presigning and its `AmazonS3Config`, `satellites/Nx.FCM`, and any change to `Nx.Satellites.Http` or `GuardedMediaDownloader`.
- Changing S3 request shape, key layout, bucket policy, size limits, timeouts, host allowlists or retry/dead-letter policy.
- New wire packets, contracts, migrations, `AuditAction` values or configuration keys; making the library a NuGet package or referencing it from `server/`, `ui/`, `app/`.
