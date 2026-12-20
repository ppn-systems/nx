# 253 — Read the Messenger webhook body without a per-request 1 MiB allocation and verify signatures without allocating

> **Type:** perf
> **Scope:** `satellites/sidecar` (Messenger webhook hot path)
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.Sidecar/Messenger/MessengerWebhookBodyReader.cs` (new)
> - `satellites/Nx.Sidecar/Messenger/MessengerSignatureVerifier.cs`
> - `satellites/Nx.Sidecar/Endpoints/MessengerWebhookEndpoints.cs`
> - `tests/satellites/Nx.Sidecar.Tests/MessengerWebhookBodyReaderTests.cs` (new)
> - `tests/satellites/Nx.Sidecar.Tests/MessengerSignatureVerifierTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/SidecarWebhookStructureTests.cs` (new)

## Context

`POST /webhooks/facebook` is the Sidecar's only high-volume route (every customer message of every connected Page). Its body handling and signature check allocate on every request even though bodies are typically a few hundred bytes, and the body buffer is returned to the shared pool with its message text still inside. This prompt (1) sizes the body buffer to the request and never asks the pool for an array larger than the pool can cache, (2) clears the buffer when it is returned (webhook bodies carry message text and PSIDs), and (3) makes the HMAC check and verify-token check allocation-free while staying fixed-time. No new HTTP endpoint, no contract, schema or wire change; the pipeline order stays size cap, signature over the raw bytes, JSON parse, database (`AGENTS.md` Sidecar rule; `MessengerWebhookEndpoints.cs:84-85`).

## Findings

- Verified: the cap is `MessengerMaxBodyBytes = 1_048_576` — `satellites/Nx.Sidecar/Endpoints/MessengerWebhookEndpoints.cs:90`.
- Verified: every POST rents `MessengerMaxBodyBytes + 1` bytes (1,048,577) regardless of the real body size — `MessengerWebhookEndpoints.cs:133`. `ArrayPool<byte>.Shared` caches arrays of at most 1,048,576 bytes (1 MiB), so a 1,048,577-byte request is served by a fresh large-object-heap allocation on every call and the matching `Return` (`MessengerWebhookEndpoints.cs:204`) cannot retain it.
- Verified: the buffer is returned without clearing — `ArrayPool<byte>.Shared.Return(buffer)` at `MessengerWebhookEndpoints.cs:204` (no `clearArray`), so webhook JSON (message text, PSIDs) stays in a pooled array.
- Verified: `IsValidSignature` allocates per request: `Convert.FromHexString` to a new `byte[]` (`MessengerSignatureVerifier.cs:33`), and `Matches` allocates the UTF-8 secret (`:62`, `Encoding.UTF8.GetBytes(secret)`) and the MAC (`HMACSHA256.HashData(...)` returning `byte[]`, `:62`) — twice when a previous secret is configured and the first does not match. `IsValidVerifyToken` allocates two UTF-8 arrays and two hash arrays (`:55-56`).
- Verified: comparisons are already fixed-time over equal-length buffers (`CryptographicOperations.FixedTimeEquals`, `:57`, `:63`); the length check (`:25`) and prefix check (`:20`) reject on public header shape only. This must not change.
- Verified: the endpoint tests that pin observable behaviour are `Post_BodyOverCap_Returns413`, `Post_ChunkedBodyOverCap_Returns413`, `Post_BodyExactlyAtCap_WithValidSignature_Returns200`, `Post_SignatureComputedOverDifferentBytesThanSent_Returns401` and `Logs_NeverContainBodyTextTokensOrSecrets` in `tests/satellites/Nx.Sidecar.Tests/MessengerWebhookEndpointTests.cs:107-216`. They must keep passing unmodified.
- Verified: the allocation-assertion pattern already used in the repo is `GC.GetAllocatedBytesForCurrentThread()` around a warmed-up loop — `tests/app/Nx.UI.Tests/VietnameseTextFolderTests.cs:50-57`.
- Verified: `Nx.Sidecar` exposes internals to the test project (`satellites/Nx.Sidecar/Nx.Sidecar.csproj` `InternalsVisibleTo Nx.Sidecar.Tests`); the Sidecar is not in `server/`, so `System.Security.Cryptography` is allowed here (it is already used at `MessengerSignatureVerifier.cs:5`).
- Verified: `satellites/Nx.Satellites.Runtime` was reviewed and has no dead or duplicated code (each of its four types has callers in both connector supervisors or their tests); leave it alone.
- Suspected: whether `HMACSHA256.TryHashData` is allocation-free on every CI platform. Check by running the new allocation test locally once before committing; if it allocates a constant small amount per call, keep the per-call bound in the test (see Tasks 4) rather than weakening the structural guards.

## Tasks

1. Create `satellites/Nx.Sidecar/Messenger/MessengerWebhookBodyReader.cs` (2-line PPN Systems Apache-2.0 header, `namespace Nx.Sidecar.Messenger;`, explicit types, `this.` on instance members) with:
   - `internal sealed class MessengerWebhookBody : IDisposable` exposing `ReadOnlyMemory<byte> Memory` and `int Capacity` (length of the rented array), and whose `Dispose()` calls `ArrayPool<byte>.Shared.Return(array, clearArray: true)` exactly once (idempotent).
   - `internal static class MessengerWebhookBodyReader` with `public static async Task<MessengerWebhookBody?> ReadAsync(Stream body, long? declaredLength, int maxBytes, CancellationToken ct)` returning `null` when the body exceeds `maxBytes` (the endpoint maps `null` to 413 exactly as today) and a non-null lease otherwise.
   - Sizing: first rent = `Math.Clamp(declaredLength ?? 8192, 512, maxBytes)` bytes (never more than `maxBytes`, so never above the 1 MiB pool ceiling). When the buffer is full and `total < maxBytes`, rent `Math.Min(buffer.Length * 2, maxBytes)`, copy, and return the old array with `clearArray: true`. When `total == maxBytes` and the buffer is full, probe with a 1-byte read into a small `new byte[1]` (rare path): a byte present means oversize (`null`), end of stream means the body is exactly at the cap and is accepted (preserves `Post_BodyExactlyAtCap_WithValidSignature_Returns200`).
   - Every non-success exit (oversize, exception, cancellation) must return the rented array with `clearArray: true` before leaving; no array may leak.
2. Edit `satellites/Nx.Sidecar/Endpoints/MessengerWebhookEndpoints.cs` `HandlePostAsync`: replace the inline `ArrayPool<byte>.Shared.Rent(MessengerMaxBodyBytes + 1)` read loop and the `finally` `Return` (`:133-157`, `:202-205`) with `using MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(request.Body, request.ContentLength, MessengerMaxBodyBytes, ct)`; `null` returns `Results.StatusCode(StatusCodes.Status413PayloadTooLarge)`; keep the existing `BadHttpRequestException` -> 413 catch around the read; pass `lease.Memory.Span` to `IsValidSignature` and `lease.Memory` to `processor.ProcessAsync`. Keep the declared-length 413 check (`:122-125`), the `IHttpMaxRequestBodySizeFeature` assignment (`:127-131`), the order (signature before role gate before processor) and all log calls unchanged. `ArrayPool` must no longer be referenced in this file.
3. Edit `satellites/Nx.Sidecar/Messenger/MessengerSignatureVerifier.cs` so `IsValidSignature` and `IsValidVerifyToken` allocate nothing on every path (keep the public static signatures so callers and tests compile):
   - Decode the 64 hex characters with `Convert.FromHexString(ReadOnlySpan<char>, Span<byte>, out int, out int)` (or `Convert.TryFromHexString`) into `Span<byte> supplied = stackalloc byte[32]`; a decode failure or `bytesWritten != 32` returns `false` (keep the `StartsWith(Prefix)` and `Length == Prefix.Length + 64` checks first).
   - `Matches`: encode the secret with `Encoding.UTF8.GetBytes(secret, Span<byte>)` into `stackalloc byte[256]` when `Encoding.UTF8.GetMaxByteCount(secret.Length) <= 256`, otherwise into a rented/new array (cold path only); compute the MAC with `HMACSHA256.TryHashData(key, rawBody, Span<byte> destination = stackalloc byte[32], out int written)`; compare with `CryptographicOperations.FixedTimeEquals(mac, supplied)` over two 32-byte spans. Zero the key span with `CryptographicOperations.ZeroMemory` before returning.
   - `IsValidVerifyToken`: hash both strings with `SHA256.TryHashData` over stackalloc UTF-8 buffers (same 256-byte rule, heap fallback for longer values) into two `stackalloc byte[32]` spans and compare with `FixedTimeEquals`. Do not replace this with `string.Equals`/`SequenceEqual` (the hash-then-compare is what makes the comparison independent of the token length).
4. Create `tests/satellites/Nx.Sidecar.Tests/MessengerWebhookBodyReaderTests.cs` (xUnit, `MemoryStream`, no Kestrel):
   - `ReadAsync_SmallBody_RentsFarLessThanTheCap`: body of 2,000 bytes, `declaredLength` 2,000, `maxBytes` 1_048_576 -> lease `Memory` equals the bytes and `Capacity <= 4096`.
   - `ReadAsync_BodyLargerThanDeclaredAndInitialBuffer_GrowsAndKeepsAllBytes`: 100,000-byte body with `declaredLength: null` -> `Memory.ToArray()` equals the input and `Capacity <= 1_048_576`.
   - `ReadAsync_NeverRentsMoreThanThePoolCeiling`: body of exactly 1_048_576 bytes -> non-null lease with `Capacity <= 1_048_576` (this fails on the old `cap + 1` rent).
   - `ReadAsync_OneByteOverTheCap_ReturnsNull` and `ReadAsync_ChunkedOverTheCap_ReturnsNull` (stream that reports no length, `declaredLength: null`, `maxBytes + 1024` bytes).
   - `Dispose_ClearsTheRentedBuffer`: read a body containing the ASCII bytes of `"MESSAGE-TEXT-MARKER"`, take the backing array via `System.Runtime.InteropServices.MemoryMarshal.TryGetArray(lease.Memory, out ArraySegment<byte> segment)` before disposing, dispose, then assert every byte of `segment.Array` is `0`. Dispose twice and assert no exception.
   - `ReadAsync_RepeatedSmallBodies_AllocateWellBelowOneRequestWorthOfCap`: warm up with 3 reads, then 20 reads of a 2,000-byte body; assert `GC.GetAllocatedBytesForCurrentThread()` delta `< 1_048_576` in total (the old code allocated about 20 MiB for the same loop).
5. Edit `tests/satellites/Nx.Sidecar.Tests/MessengerSignatureVerifierTests.cs`; keep every existing test and add:
   - `IsValidSignature_AllPaths_DoNotAllocate`: build the valid, wrong-secret, tampered-body and previous-secret headers first (outside the measured region), warm up each call, then run 1,000 iterations of the four calls and assert `(GC.GetAllocatedBytesForCurrentThread() - before) / 4000 < 32` bytes per call (assertion on the average so a constant runtime artefact cannot flake it; the old code is above 200 bytes per call).
   - `IsValidVerifyToken_DoesNotAllocate`: same pattern with equal, different and null inputs, `< 32` bytes per call.
   - `IsValidSignature_SecretLongerThanStackBuffer_StillVerifies`: a 600-character secret signs and verifies (exercises the heap fallback), and a body signed with a different 600-character secret is rejected.
   - `IsValidSignature_UppercaseHexHeader_Accepted` (Meta sends lowercase; `Convert.FromHexString` accepts both — pins today's behaviour) and `IsValidSignature_NonAsciiSecret_Verifies`.
6. Create `tests/architecture/Nx.Architecture.Tests/SidecarWebhookStructureTests.cs` (`namespace Nx.Architecture.Tests;`, text guards using `RepositoryLayout.Root` like `SatelliteSweepStructureTests`):
   - `WebhookEndpoint_DoesNotRentTheBodyBufferItself`: `MessengerWebhookEndpoints.cs` contains `MessengerWebhookBodyReader.ReadAsync` and does not contain `ArrayPool`.
   - `SidecarArrayPoolReturns_AlwaysClearTheBuffer`: for every `*.cs` under `satellites/Nx.Sidecar` (excluding `obj`/`bin`), every occurrence of `ArrayPool<byte>.Shared.Return(` is followed on the same statement by `clearArray: true`, and no file contains `Rent(MessengerMaxBodyBytes`.
   - `SignatureVerifier_StaysFixedTimeAndAllocationFree`: `MessengerSignatureVerifier.cs` contains `CryptographicOperations.FixedTimeEquals` and `stackalloc`, and contains none of `SequenceEqual`, `string.Equals(` , `HMACSHA256.HashData(`, `SHA256.HashData(`, `FromHexString(headerValue.AsSpan(Prefix.Length))` (the allocating overloads).
   - `Sidecar_MapsOnlyTheThreeAllowedSurfaces`: scan `satellites/Nx.Sidecar/**/*.cs` for `Map(Get|Post|Put|Delete|Patch|Methods)\(\s*"([^"]+)"` and assert the set of route literals is a subset of `/webhooks/facebook`, `/storage/presign`, `/storage/objects/{organizationId:guid}/{objectId:guid}`, `/healthz` (locks the `AGENTS.md` HTTP rule; verified today: `Program.cs:88`, `MessengerWebhookEndpoints.cs:94,109`, `PresignEndpoints.cs:153`, `LocalObjectStorageEndpoints.cs:218,250`).

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `review-gates`, `testing`, `omnichannel`. No new HTTP endpoint; never log message text, PSIDs, tokens or signatures (`Logs_NeverContainBodyTextTokensOrSecrets` must keep passing); the signature must still be checked over the exact received bytes before JSON parse or database access.
- The signature and verify-token comparisons stay fixed-time (`CryptographicOperations.FixedTimeEquals` over equal-length buffers). Wrong fix: early-exit comparisons, comparing hex strings, or skipping the second (previous-secret) MAC to save time.
- Wrong fix: pooling a 1 MiB array "once" in a static field. A single static buffer is shared across concurrent requests and keeps message text alive; the lease must be per request and cleared on dispose.
- Wrong fix: lowering or raising `MessengerMaxBodyBytes` or removing the `IHttpMaxRequestBodySizeFeature`/declared-length checks. The cap stays 1 MiB and exactly-at-cap bodies stay accepted.
- Do not add tests that cap or pin a source file's line count; guards are structural only (forbidden references, required types). Never weaken or skip an existing test.
- C# 14 / AOT: 2-line header, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names, warnings as errors (`Nx.Sidecar` is `PublishAot=true`, `EnableAotAnalyzer`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `MessengerWebhookEndpoints.cs` no longer references `ArrayPool` and reads the body only through `MessengerWebhookBodyReader.ReadAsync`; `MessengerWebhookBodyReaderTests.ReadAsync_NeverRentsMoreThanThePoolCeiling` passes (a 1,048,576-byte body yields `Capacity <= 1_048_576`).
- [ ] `MessengerWebhookBodyReaderTests.Dispose_ClearsTheRentedBuffer` passes: after dispose every byte of the backing array is `0`.
- [ ] `ReadAsync_OneByteOverTheCap_ReturnsNull` and `ReadAsync_ChunkedOverTheCap_ReturnsNull` pass, and the unmodified endpoint tests `Post_BodyOverCap_Returns413`, `Post_ChunkedBodyOverCap_Returns413` (`413`), `Post_BodyExactlyAtCap_WithValidSignature_Returns200` (`200`) and `Post_SignatureComputedOverDifferentBytesThanSent_Returns401` (`401`) pass.
- [ ] `MessengerSignatureVerifierTests.IsValidSignature_AllPaths_DoNotAllocate` and `IsValidVerifyToken_DoesNotAllocate` pass (average `< 32` bytes per call), and all pre-existing verifier tests pass unchanged.
- [ ] `SidecarWebhookStructureTests` (four methods above) pass and would fail if `ArrayPool<byte>.Shared.Rent(MessengerMaxBodyBytes + 1)`, an unclearing `Return`, `HMACSHA256.HashData(`, or an extra `MapGet("/...")` route came back.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~MessengerWebhookBodyReaderTests|FullyQualifiedName~MessengerSignatureVerifierTests|FullyQualifiedName~MessengerWebhookEndpointTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(No Docker locally: Testcontainers-based Sidecar tests such as `MessengerWebhookStagingIntegrationTests` and `AwsS3ObjectUrlPresignerS3CompatTests` run only in CI; the filter above avoids them.)

## Out of scope

- Splitting `MessengerWebhookProcessor.cs` (it holds six types: `MessengerWebhookProcessor.cs:231-316`) and any change to staging (one transaction per event, `:412-417`), role-gate or JSON models.
- `LocalObjectStorageEndpoints.cs` duplicate ticket checks (development-only fallback), `PresignEndpoints.cs`, `AwsS3ObjectUrlPresigner.cs`.
- `satellites/Nx.Satellites.Runtime` (reviewed, nothing to remove), any schema/migration, wire contract, golden manifest or `WireProtocol.Version` change.
