# 167 — Extract the outbound media SSRF guard into one shared satellite library

> **Coordinator decisions (binding):**
> - **Empty body:** Zalo stops storing empty media. `EmptyBody` is a permanent failure; this is accepted and tested.
> - **Out of scope:** merging `MediaSniffer`, `IMediaBlobStore` and `S3MediaBlobStore` is a follow-up, not this prompt.
> - **Approved extra:** if a connector test csproj needs an explicit `ProjectReference` to `Nx.Satellites.Http`, add it. No blocker issue is needed for that.
> - **Never weaken guard behaviour.** The Messenger behaviour stays identical.
> - **Merging:** merge origin/master often and never rebase.


> **Type:** refactor
> **Scope:** `satellites/Nx.Satellites.Http` (new shared library), `satellites/Nx.Connector.Messenger`, `satellites/Nx.Connector.Zalo`
> **Depends on:** 155 (Messenger attachment re-hosting, merged as #221). Merge-order note: no other open prompt (162–166) touches these paths.
> **Declared paths:**
> - `satellites/Nx.Satellites.Http/Nx.Satellites.Http.csproj` (new)
> - `satellites/Nx.Satellites.Http/GuardedMediaDownloader.cs` (new)
> - `satellites/Nx.Satellites.Http/MediaDownloadResult.cs` (new; holds `MediaDownloadFailure`, `MediaDownloadResult`, `BlockedAddressException`)
> - `satellites/Nx.Satellites.Http/ContentTypeSniffer.cs` (new; one delegate)
> - `satellites/Nx.Connector.Messenger/Media/MessengerMediaDownloader.cs` (delete)
> - `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs`
> - `satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj`
> - `satellites/Nx.Connector.Messenger/Program.cs`
> - `satellites/Nx.Connector.Messenger/Internal/Logging.cs`
> - `satellites/Nx.Connector.Zalo/Media/ZaloMediaDownloader.cs` (delete)
> - `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs`
> - `satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj`
> - `satellites/Nx.Connector.Zalo/Program.cs`
> - `satellites/Nx.Connector.Zalo/Internal/Logging.cs`
> - `satellites/Nx.Satellites.slnx`
> - `Nx.sln`
> - `tests/Nx.Tests.slnx`
> - `deploy/docker/connector-messenger.Dockerfile`
> - `deploy/docker/connector-zalo.Dockerfile`
> - `.github/workflows/ci.yml`
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`
> - `tests/satellites/Nx.Satellites.Http.Tests/Nx.Satellites.Http.Tests.csproj` (new)
> - `tests/satellites/Nx.Satellites.Http.Tests/GuardedMediaDownloaderTests.cs` (new; moved from the Messenger test)
> - `tests/satellites/Nx.Satellites.Http.Tests/TestHandlers.cs` (new; minimal copy of `ScriptedHandler`, `HangingHandler`, `MediaBytes`)
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaDownloaderTests.cs` (delete)
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerInboundMediaProcessorTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaRehosterTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaDownloaderTests.cs` (delete)
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaPipelineTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaGuardTests.cs` (new)

## Context

PR #221 (prompt 155) gave `satellites/Nx.Connector.Messenger` a hardened outbound-fetch SSRF guard, while `satellites/Nx.Connector.Zalo` still carries the older, weaker copy of the same class. Two copies of security code drift: Zalo currently lets `198.18.0.0/15`, `192.0.0.0/24`, documentation ranges, `64:ff9b::/96` and `2001:db8::/32` through, and its connect-time check throws a plain `HttpRequestException`, so a blocked address is retried as a transient transport error. AGENTS.md keeps connectors as isolated satellite processes that may not reference each other (`LayerDependencyTests.SatelliteProjects_StayIsolatedFromHostHandlersAndEachOther`), so the shared code cannot live in one connector; it goes in a third, dependency-free satellite library that both reference. The result is one guard (HTTPS only, label-boundary suffix allowlist on every hop, pre-flight and connect-time address check, manual redirect re-validation, streaming size cap, timeout) with provider-specific host allowlists still supplied by each connector's own options.

## Findings

- Verified: the hardened guard is `MessengerMediaDownloader` with `IsForbiddenAddress`, `IsAllowedHost`, `ConnectGuardedAsync`, `CreateGuardedHandler`, `MediaDownloadFailure` (incl. `EmptyBody`, `UnsupportedType`, `TypeMismatch`), `MediaDownloadResult` (`HttpStatusCode`, `IsTransient`) and `BlockedAddressException` — `satellites/Nx.Connector.Messenger/Media/MessengerMediaDownloader.cs:1-379`.
- Verified: the weak copy is `ZaloMediaDownloader`; its `IsForbiddenAddress` only covers loopback/private/link-local/CGNAT/multicast/ULA, its `ConnectCallback` throws `HttpRequestException("Blocked address.")`, and its result has no `HttpStatusCode`/`IsTransient` — `satellites/Nx.Connector.Zalo/Media/ZaloMediaDownloader.cs:77-286`.
- Verified: the only downloader dependency on connector code is `MediaSniffer.SniffContentType(ReadOnlySpan<byte>)`; the two `MediaSniffer` copies differ (145 vs 91 lines) — `satellites/Nx.Connector.Messenger/Media/MessengerMediaDownloader.cs:302`, `satellites/Nx.Connector.Zalo/Media/ZaloMediaDownloader.cs:248`, `satellites/Nx.Connector.*/Media/MediaSniffer.cs`.
- Verified: host allowlists already come from per-connector options and are passed to the downloader constructor — `satellites/Nx.Connector.Messenger/Program.cs:113-115`, `satellites/Nx.Connector.Zalo/Program.cs:92-93`.
- Verified: the only non-test consumers of the downloader types are the two rehosters, the two `Program.cs` files and the two `Internal/Logging.cs` (`MediaDownloadFailed`, and Messenger `MediaDeadLettered`, take `MediaDownloadFailure`) — `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs:19,33,72`, `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs:27,76`, `satellites/Nx.Connector.Messenger/Internal/Logging.cs:57-67`, `satellites/Nx.Connector.Zalo/Internal/Logging.cs:56-57`.
- Verified: `ZaloAvatarRefresher` does not use the downloader directly (it goes through `ZaloMediaRehoster.RehostAvatarAsync`) — `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs:69-70`.
- Verified: the architecture test fails on any satellite project not registered in `s_allowedSatelliteReferences` ("Unregistered satellite project") and restricts which satellites may reference which — `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:43-48,200-231`. Projects are auto-discovered from `satellites/**/*.csproj` — `tests/architecture/Nx.Architecture.Tests/RepositoryLayout.cs:75-110`. Type names starting with `Nx`/containing `Nalix`/`Avalonia` fail `NoDeclaredTypes_UseForbiddenPrefixesOrLowercaseUiAcronym` — `LayerDependencyTests.cs:560-585`.
- Verified: the connector Dockerfiles `COPY` each referenced `.csproj` before `dotnet restore`, so a new project reference breaks the image build unless its csproj is copied — `deploy/docker/connector-messenger.Dockerfile:9-17`, `deploy/docker/connector-zalo.Dockerfile:9-17`.
- Verified: CI's `satellites` test shard lists test projects and an `expected: 3` count, and the aggregated test step runs each test project explicitly — `.github/workflows/ci.yml:83-85,175-179`. AOT publish jobs already cover both connectors and trigger on any `satellites/` change — `.github/workflows/ci.yml:58,198-204`.
- Verified: central package management is on (`Directory.Packages.props`); the new library needs no `PackageReference` (BCL only), so `Directory.Packages.props` is unchanged. `Directory.Build.props` already sets `IsAotCompatible`/`IsTrimmable` true, warnings as errors, and `GenerateDocumentationFile` true (public members need XML docs or CS1591 breaks the build).
- Verified: existing downloader tests are Messenger's (385 lines, superset incl. `IsForbiddenAddress` theories, `ConnectGuardedAsync`, handler wiring, status mapping) and Zalo's (227 lines, a strict subset in behaviour) — `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaDownloaderTests.cs`, `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaDownloaderTests.cs`.
- Verified (behaviour delta to accept): Zalo today returns a success with an empty body for a 200 with zero bytes (`ZaloMediaDownloader.cs:246-248`); the shared guard returns `EmptyBody`, a permanent failure, so Zalo stops storing empty media objects. This is part of the hardened behaviour being adopted, not a new feature; cover it with a test (Task 6).
- Suspected: none that block. One check for the executor: confirm with `grep -rn "ZaloMediaDownloader\|MessengerMediaDownloader\|MediaDownloadFailure\|MediaDownloadResult\|BlockedAddressException" satellites tests` that no file outside the Declared paths references the removed types; if one does, stop and file a blocker issue.

## Tasks

1. **Create the library** `satellites/Nx.Satellites.Http/Nx.Satellites.Http.csproj`: a plain `Microsoft.NET.Sdk` class library (no `OutputType`, no `PublishAot`), no `PackageReference`, no `ProjectReference`, with `<InternalsVisibleTo Include="Nx.Satellites.Http.Tests" />`. Name rationale: `Nx.Satellites.Http` follows the existing `Nx.<Layer>.<Concern>` pattern; it must not contain `Core` or `Admin`. Root namespace is `Nx.Satellites.Http` (inherited from `RootNamespace=$(MSBuildProjectName)`).
2. **Move the types** into `satellites/Nx.Satellites.Http/`, copying the bodies from the Messenger files verbatim apart from the renames below, with the 2-line PPN Systems Apache-2.0 header and explicit types:
   - `MediaDownloadResult.cs`: `public enum MediaDownloadFailure` (same members, same order), `public sealed record MediaDownloadResult(MediaDownloadFailure Failure, byte[] Bytes, string ContentType, int HttpStatusCode = 0)` with `IsSuccess`, `IsTransient` (unchanged mapping: `Timeout`/`Transport` transient; `HttpStatus` transient only for 408, 429, >= 500) and `Fail(...)`, and `public sealed class BlockedAddressException : HttpRequestException`.
   - `ContentTypeSniffer.cs`: `public delegate string ContentTypeSniffer(ReadOnlySpan<byte> bytes);` (the connectors' `MediaSniffer.SniffContentType` stays in each connector; the two sniffers are NOT merged here).
   - `GuardedMediaDownloader.cs`: `public sealed class GuardedMediaDownloader : IDisposable`, the former `MessengerMediaDownloader` body. Constructor becomes `GuardedMediaDownloader(IReadOnlyList<string> hostSuffixes, long maxBytes, TimeSpan timeout, ContentTypeSniffer sniffer, HttpMessageHandler? handler = null, Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)`; `ReadCappedAsync` calls `_sniffer(bytes)` instead of `MediaSniffer`. Keep `public static bool IsForbiddenAddress(IPAddress)`, `public static bool IsAllowedHost(string, IReadOnlyList<string>)`, `public long MaxBytes`, `public Task<MediaDownloadResult> DownloadAsync(string, CancellationToken)`; keep `internal static ConnectGuardedAsync(...)` and `internal static CreateGuardedHandler()` internal. Rewrite the class summary to say the allowlist is supplied by the caller (remove "Meta CDN"). Every public type and member needs an XML doc comment.
   - Do not change any range, status mapping, redirect limit (3), 16 KiB chunk, 10 s connect timeout, `UseProxy = false`, or `AllowAutoRedirect = false`.
3. **Wire Messenger:** in `satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj` add `<ProjectReference Include="..\Nx.Satellites.Http\Nx.Satellites.Http.csproj" />`; delete `Media/MessengerMediaDownloader.cs`; in `MessengerMediaRehoster.cs` add `using Nx.Satellites.Http;` and replace the `MessengerMediaDownloader` field/ctor parameter type with `GuardedMediaDownloader`; in `Program.cs` construct `new GuardedMediaDownloader(mediaOptions.HostSuffixes, mediaOptions.MaxBytes, mediaOptions.DownloadTimeout, MediaSniffer.SniffContentType)` and update the `using`/variable types; in `Internal/Logging.cs` change the two `Nx.Connector.Messenger.Media.MediaDownloadFailure` parameter types to `Nx.Satellites.Http.MediaDownloadFailure` (EventIds 5434 and 5437 and message texts unchanged).
4. **Wire Zalo:** same edits in `satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj`, delete `Media/ZaloMediaDownloader.cs`, update `Media/ZaloMediaRehoster.cs` (field/ctor type `GuardedMediaDownloader`, `using Nx.Satellites.Http;`), `Program.cs` (`new GuardedMediaDownloader(media.HostSuffixes, media.MaxBytes, media.DownloadTimeout, MediaSniffer.SniffContentType)`), and `Internal/Logging.cs` (EventId 5215 parameter type). Do not touch `ZaloMediaOptions.cs`: the Zalo host suffix defaults and validation stay in Zalo configuration. Do not add any Zalo logic to the shared library.
5. **Solutions and packaging:**
   - `satellites/Nx.Satellites.slnx`: add `<Project Path="Nx.Satellites.Http/Nx.Satellites.Http.csproj" />` in alphabetical position among the satellite entries.
   - `Nx.sln`: add the project under the existing `satellites` solution folder (new GUID, same `{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}` type, nested in `{B77E79FF-D740-8C4D-24D7-277313091DAA}`, all `Debug|Release` x `Any CPU` configuration lines like the sibling projects). Production projects only: the test project is not added to `Nx.sln`.
   - `tests/Nx.Tests.slnx`: add the library under `/satellites/` and the new test project under `/tests/satellites/`.
   - `Directory.Packages.props`: unchanged (no packages); state this in the PR description.
   - Both Dockerfiles: add `COPY satellites/Nx.Satellites.Http/Nx.Satellites.Http.csproj satellites/Nx.Satellites.Http/` next to the connector csproj `COPY` line, before `dotnet restore`.
   - `.github/workflows/ci.yml`: add `tests/satellites/Nx.Satellites.Http.Tests/Nx.Satellites.Http.Tests.csproj` to the `satellites` shard `projects:` list, bump that shard's `expected: 3` to `4`, and add `dotnet test tests/satellites/Nx.Satellites.Http.Tests/Nx.Satellites.Http.Tests.csproj -c Release --no-build --verbosity minimal` to the test step next to the other satellite tests. No change to the AOT publish matrix (the library is published inside both connectors).
6. **Architecture tests** (`tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`): in `s_allowedSatelliteReferences` add `["Nx.Satellites.Http"] = []` and append `"Nx.Satellites.Http"` to the allowed lists of `Nx.Connector.Zalo` and `Nx.Connector.Messenger` only (not `Nx.Sidecar`, not `Nx.FCM`). Do not weaken any other rule. Add one test `SatelliteHttpLibrary_ReferencesNoProjectsOrPackages` asserting the discovered `Nx.Satellites.Http` project has zero `ProjectReferences` and zero `PackageReferences`.
7. **Shared tests** in new project `tests/satellites/Nx.Satellites.Http.Tests/` (`IsTestProject` true, `PackageReference` `Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio` only; `ProjectReference` to `..\..\..\satellites\Nx.Satellites.Http\Nx.Satellites.Http.csproj`):
   - `TestHandlers.cs`: copy only `ScriptedHandler`, `HangingHandler`, `MediaBytes` (and what they need) from `tests/satellites/Nx.Connector.Messenger.Tests/FakeMedia.cs` into namespace `Nx.Satellites.Http.Tests`; the connector test projects keep their own `FakeMedia.cs` untouched.
   - `GuardedMediaDownloaderTests.cs`: move every test from `MessengerMediaDownloaderTests.cs` (rename class, use a local trivial sniffer `static b => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 ? "image/jpeg" : "application/octet-stream"` or the equivalent matching the fixtures), keeping all `IsForbiddenAddress` theory rows, `ConnectGuardedAsync` `BlockedAddressException` tests, handler-wiring test, status-mapping, redirect, timeout, size cap and suffix tests. Add `Download_DoesNotEmitAuthorizationOrCookie` only if it is not already present (it is, so just move it). Add theory rows for the ranges the Zalo copy missed if absent: `198.18.0.1`, `198.19.255.255`, `192.0.0.1`, `192.0.2.7`, `198.51.100.9`, `203.0.113.9`, `240.0.0.1`, `255.255.255.255`, `64:ff9b::7f00:1`, `2001:db8::1`, `::ffff:169.254.169.254` (forbidden) and public rows `8.8.8.8`, `1.1.1.1`, `2606:4700:4700::1111` (allowed).
   - Delete `MessengerMediaDownloaderTests.cs` and `ZaloMediaDownloaderTests.cs`.
8. **Fix remaining connector tests to compile:** in `MessengerInboundMediaProcessorTests.cs` and `MessengerMediaRehosterTests.cs` replace `new MessengerMediaDownloader(...)` with `new GuardedMediaDownloader(..., MediaSniffer.SniffContentType, handler, resolver)` and add `using Nx.Satellites.Http;`; in `ZaloMediaPipelineTests.cs` do the same for `Downloader(...)` (the Zalo and Messenger test projects reach the library through their connector project reference; add an explicit `ProjectReference` to the library in a connector test csproj only if the build requires it, and if so add that csproj to Declared paths via a blocker issue rather than editing it ad hoc).
9. **Zalo regression tests** in new `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaGuardTests.cs` (these prove Zalo reaches the hardened behaviour end to end through `ZaloMediaRehoster`):
   - `Rehost_ResolvingToBenchmarkRange_IsRefusedWithoutAnyRequestOrUpload`: downloader built with suffix `zadn.vn` and a resolver returning `198.18.0.1`; `RehostAvatarAsync` returns `null`, the `ScriptedHandler` saw 0 requests and `FakeBlobStore` stored 0 objects.
   - `Rehost_EmptyBody_IsNotStored`: a 200 with zero bytes returns `null` and stores nothing (documents the accepted `EmptyBody` change).
   - `ZaloSuffixes_StayInZaloOptions`: with default Zalo media options, `"s120-ava-talk.zadn.vn"` is allowed and `"xzadn.vn"` / `"zadn.vn.example"` are refused by `GuardedMediaDownloader.IsAllowedHost` using `ZaloMediaOptions`' suffix list (read the real default from `ZaloMediaOptions`, do not hard-code a copy).

## Constraints

- No behaviour change except Zalo gaining the Messenger guard (and with it `EmptyBody` and transient/permanent classification, which the Zalo rehoster does not branch on). Messenger observable behaviour must be byte-for-byte equivalent: same failure codes, same `IsTransient` mapping, same log EventIds and messages. Every moved Messenger test must pass unmodified in meaning (`csharp-aot`, `omnichannel`, `testing`, `do-not-do`).
- No speculative contracts: add no wire packets, no options, no config keys, no new failure codes, no new public API beyond what the moved code already exposes plus the `ContentTypeSniffer` delegate.
- Naming: the project is `Nx.Satellites.Http`; do not put `Core` or `Admin` in any new project or type name, and never prefix a C# type name with `Nx` (`GuardedMediaDownloader`, not `NxMediaDownloader`) — enforced by `NoDeclaredTypes_UseForbiddenPrefixesOrLowercaseUiAcronym`.
- AOT discipline (`csharp-aot`): no reflection, no `System.Linq.Expressions`, no `Activator`, no new packages; the library must keep `IsAotCompatible`/`IsTrimmable` (inherited) and 0 warnings; 2-line PPN Systems Apache-2.0 header; explicit types (no `var`); keep the `#pragma warning disable CA2000` blocks exactly where the moved code has them. The library must not log (satellite logging rules require `[LoggerMessage]` in `Internal/Logging.cs`; the library returns failure codes only, URLs carry tokens and are never logged).
- Plausible wrong fixes, rejected: (a) making Zalo reference Messenger or vice versa — violates satellite isolation and the architecture test; (b) putting the guard in `server/Nx.Infrastructure` or `Nx.Abstractions` — it would leak HTTP concerns into the host and every server consumer; (c) keeping a thin `ZaloMediaDownloader` wrapper that re-implements `IsForbiddenAddress` — that is exactly the duplicate being deleted; (d) merging the two `MediaSniffer` classes or `IMediaBlobStore`/`S3MediaBlobStore` copies in this prompt — separate concern, separate prompt; (e) moving Zalo/Messenger host suffix lists into the library — they stay in `ZaloMediaOptions`/`MessengerMediaOptions`.
- Do not take a dependency on `System.Net.Http` extras, `Microsoft.Extensions.Http` or `Polly`; the library is BCL only.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Do not create or edit `docs/execution/` files other than this one's status.

## Definition of done

- [ ] `satellites/Nx.Connector.Messenger/Media/MessengerMediaDownloader.cs` and `satellites/Nx.Connector.Zalo/Media/ZaloMediaDownloader.cs` no longer exist; `grep -rn "IsForbiddenAddress" satellites` matches only `satellites/Nx.Satellites.Http/GuardedMediaDownloader.cs`.
- [ ] `GuardedMediaDownloader.IsForbiddenAddress` returns `true` for `198.18.0.1`, `192.0.0.1`, `203.0.113.9`, `240.0.0.1`, `64:ff9b::7f00:1`, `2001:db8::1`, `::ffff:169.254.169.254` and `false` for `8.8.8.8`, `1.1.1.1`, `2606:4700:4700::1111` (tests in `GuardedMediaDownloaderTests`).
- [ ] `GuardedMediaDownloader.ConnectGuardedAsync` throws `BlockedAddressException` for a host resolving to `127.0.0.1`, and a download through `CreateGuardedHandler()` whose resolver returns a forbidden address yields `MediaDownloadFailure.PrivateAddress` with `IsTransient == false` (moved tests).
- [ ] Zalo: `Rehost_ResolvingToBenchmarkRange_IsRefusedWithoutAnyRequestOrUpload` passes (`null` result, 0 requests, 0 stored blobs); `Rehost_EmptyBody_IsNotStored` passes.
- [ ] Messenger: every previously existing `MessengerMediaDownloaderTests` case exists under `GuardedMediaDownloaderTests` with the same assertions, and `MessengerMediaRehosterTests` / `MessengerInboundMediaProcessorTests` pass without assertion changes.
- [ ] `LayerDependencyTests.SatelliteProjects_StayIsolatedFromHostHandlersAndEachOther` passes with `Nx.Satellites.Http` registered, `SatelliteHttpLibrary_ReferencesNoProjectsOrPackages` passes, and `NoDeclaredTypes_UseForbiddenPrefixesOrLowercaseUiAcronym` passes.
- [ ] `Nx.sln`, `satellites/Nx.Satellites.slnx` and `tests/Nx.Tests.slnx` each contain `Nx.Satellites.Http`; `Directory.Packages.props` is unmodified; both Dockerfiles contain the new `COPY ...Nx.Satellites.Http.csproj` line before `dotnet restore`; `ci.yml` satellite shard says `expected: 4` and lists the new test project.
- [ ] `dotnet publish` of both connectors (below) exits `0` with `0 Warning(s), 0 Error(s)`; all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build satellites/Nx.Satellites.Http/Nx.Satellites.Http.csproj -c Release
dotnet publish satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
dotnet test tests/satellites/Nx.Satellites.Http.Tests/Nx.Satellites.Http.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Merging the duplicate `MediaSniffer`, `IMediaBlobStore` and `S3MediaBlobStore` classes between the connectors, or the duplicated options classes.
- Any change to `satellites/Nx.Sidecar` (its presign/S3 handoff and webhook code) or `satellites/Nx.FCM` (`WnsSender` has its own HTTP code).
- Changing Zalo's or Messenger's host allowlists, size limits, timeouts or retry/dead-letter policy.
- New wire packets, contracts, migrations, or configuration keys.
- Making `Nx.Satellites.Http` a NuGet package or referencing it from `server/`, `ui/`, `app/`.
