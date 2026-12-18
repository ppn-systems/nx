# 47 — Enforce upload size and content type: signed Content-Type, verified commit, immutable-after-commit

> **Type:** fix
> **Scope:** `satellites/sidecar` (presign), `server/storage` (commit verification, ETag recording), `app/shell` (one HTTP client); one migration
> **Depends on:** none. Parallel-safe with 48 (only the migration number can collide, see Migration), with 32, 38 and 39 except for the shared lines listed under Overlap.
> **Branch:** `fix/47-upload-size-and-type-enforcement`
> **Migration:** one new file `server/Nx.Infrastructure/Migrations/Scripts/<NNNN>_storage_object_etag.sql`. At execution time run `git fetch origin master && git ls-tree --name-only origin/master server/Nx.Infrastructure/Migrations/Scripts/` and `git ls-remote origin "refs/heads/*/[0-9]*-*"` and take the **next free number, never lower than `0011`** (`0010_audit_log_targets.sql` exists). Prompt 48 also adds a migration; whichever merges second renumbers its file (rename only).
> **Overlap (shared files, resolve by keeping both sides):** `server/Nx.Host/Program.cs` (prompt 38 edits the chat-store construction and the `StorageService` room-store argument near lines 74-96; prompt 43 edits one `PostgresDataSourceFactory.Create` call), `server/Nx.Application/Storage/StorageService.cs` (38 adds one `using`), `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs` (38 edits `ChatRoomService` construction lines only). Prompt 39 moves identity persistence and push files and does not touch storage; prompt 32 does not touch storage. Before the final push run `git fetch origin master && git merge origin/master` and re-run Verification.
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/<NNNN>_storage_object_etag.sql` (new)
> - `server/Nx.Domain/Storage/StorageDomainPolicy.cs`
> - `server/Nx.Domain/Storage/StorageObjectRecord.cs`
> - `server/Nx.Domain/Storage/StoragePresignTicket.cs` (XML doc of `Method` only)
> - `server/Nx.Abstractions/Storage/IStorageObjectStore.cs`
> - `server/Nx.Abstractions/Storage/IStoredObjectInspector.cs` (new; also holds `StoredObjectInfo` and `StoredObjectInspectionException`)
> - `server/Nx.Application/Storage/StorageService.cs`
> - `server/Nx.Infrastructure/Storage/HmacKeccakStorageTicketSigner.cs`
> - `server/Nx.Infrastructure/Storage/SidecarStoredObjectInspector.cs` (new)
> - `server/Nx.Infrastructure/Storage/SidecarInspectorJsonContext.cs` (new)
> - `server/Nx.Infrastructure/Persistence/StorageSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresStorageObjectStore.cs`
> - `server/Nx.Host/Configuration/HostOptions.cs` (one new option)
> - `server/Nx.Host/Program.cs` (the `StorageService` construction and one `HttpClient` only)
> - `deploy/.env.example` (one commented line)
> - `satellites/Nx.Sidecar/Endpoints/PresignEndpoints.cs`
> - `satellites/Nx.Sidecar/Endpoints/LocalObjectStorageEndpoints.cs`
> - `satellites/Nx.Sidecar/Storage/IObjectUrlPresigner.cs`
> - `satellites/Nx.Sidecar/Storage/AwsS3ObjectUrlPresigner.cs`
> - `satellites/Nx.Sidecar/Serialization/PresignResponse.cs`
> - `satellites/Nx.Sidecar/Internal/Logging.cs` (new messages only)
> - `app/Nx.Shell/Services/SidecarStorageHttpClient.cs`
> - `app/Nx.Shell/Serialization/SidecarClientJsonContext.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryStorageObjectStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryStoredObjectInspector.cs` (new)
> - `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs` (the six `new StorageService(` call sites only)
> - `tests/server/Nx.Application.Tests/StorageCommitVerificationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/PostgresStorageObjectEtagIntegrationTests.cs` (new)
> - `tests/satellites/Nx.Sidecar.Tests/AwsS3ObjectUrlPresignerTests.cs`
> - `tests/satellites/Nx.Sidecar.Tests/PresignEndpointTests.cs`
> - `tests/satellites/Nx.Sidecar.Tests/PresignedUploadEnforcementS3CompatTests.cs` (new)
> - `tests/app/Nx.UI.Tests/SidecarStorageHttpClientUploadTests.cs` (new)
> - `docs/execution/47-upload-size-and-type-enforcement.md`

## Context

`RequestObjectUpload` validates the declared size (10 MB for avatars/covers, 50 MB for attachments) and content type, stores them on the pending row and signs them into the presign ticket. But nothing downstream uses them: the sidecar presigns a bare PUT, the commit packet flips the row to committed without looking at the bucket, and the PUT URL stays valid for up to five more minutes, so an uploader can store any size or type and even replace an attachment after others received it. The host has no S3 credentials by design (only the sidecar does), and the locked architecture allows the sidecar only presign / S3 handoff / health, no other HTTP endpoints (`AGENTS.md`). The fix therefore signs what S3 can bind into the presigned PUT, verifies the real object at commit through a **presigned HEAD obtained from the existing `/storage/presign` endpoint**, deletes a violating object, records the ETag at commit, and re-checks the ETag on download while the original PUT URL could still be valid.

### Design decisions (and why)

1. **Content-Type is signed into the PUT** (`GetPreSignedUrlRequest.ContentType`), and the sidecar returns the exact value so the client sends the same header. A client that sends another type gets an S3 signature error; the client is changed in this prompt.
2. **Content-Length cannot be relied on to be signed.** Presigned POST with a `content-length-range` policy is the real S3 size cap, but Cloudflare R2 (a target) does not support presigned POST (from memory of R2 docs; not verified here), so it is not usable. `AWSSDK.S3`'s `GetPreSignedUrlRequest` is not known to expose Content-Length (suspected, see Finding 9). Task 2 runs one time-boxed probe; **the authoritative size check is the HEAD at commit**, which works on every backend. Consequence stated honestly: an oversized object can briefly exist in the bucket between PUT and commit and is deleted at the (rejected) commit; abandoned pending uploads need a bucket lifecycle rule, which is deployment config and out of scope.
3. **Commit verification goes through the sidecar, not through S3 credentials in the host.** The host signs a `HEAD` (or `DELETE`) ticket with the same HMAC key it already shares with the sidecar, posts it to the existing `POST /storage/presign`, receives a presigned URL signed against the **internal** S3 endpoint (`NX_S3_ENDPOINT`, so no hairpin through the public CDN host), and calls it. No new HTTP endpoint on the sidecar; clients never receive `HEAD`/`DELETE` tickets because the method is inside the signed payload and clients only get `PUT`/`GET` tickets.
4. **Overwrite after commit is made ineffective by recording the ETag at commit and re-verifying it on download while the PUT URL may still be live.** Alternatives rejected: copying to a final key needs `CopyObject` (S3 credentials in the host or a new sidecar endpoint); conditional `If-None-Match: *` on the PUT depends on per-backend support (R2/SeaweedFS unverified) and client cooperation; shortening the PUT lifetime breaks large uploads. After `UploadMutableWindow` (= 2 x `TicketLifetime` + 60 s: ticket lifetime to request the presign, plus the presigned URL lifetime, plus clock skew) the PUT URL is expired and the object is immutable (the bucket is private and nobody else holds write credentials), so the check ends and steady-state downloads cost nothing extra. **Residual risk, stated:** an uploader who races a PUT between a downloader's HEAD and GET inside that first ~10 minutes still wins; this needs the uploader's own presigned URL and tight timing, and affects only content the uploader authored.
5. **Idempotent commit**: committing an already committed object by the same uploader returns `OpStatus.Ok` without touching the bucket (today the second call returns `NotFound` because the SQL requires `status = 1`).
6. **Rejected upload leaves the row `Pending`** and the object deleted (no new status value, no migration for it). The uploader may re-PUT and re-commit inside the ticket window; every commit is verified again.
7. **GET responses force `Content-Disposition: attachment` for everything except png/jpeg/gif/webp** (the audit's last point, same files): SVG and HTML served inline from the bucket host are an XSS vector.

## Findings

All facts read from `origin/master` at `351741f` with `git show origin/master:<path>`. Nothing was compiled or run. Re-derive lines at execution time.

1. Verified: `POST /storage/presign` verifies the ticket and calls `presigner.CreatePresignedUrl(ticket.Method, ticket.ObjectKey, nowUtc, TicketLifetime)`, ignoring `ticket.ContentType` and `ticket.SizeBytes` (`satellites/Nx.Sidecar/Endpoints/PresignEndpoints.cs:25-51`). The dev fallback serves `PUT`/`GET` from disk with no size or type check and `FileMode.Create` (`LocalObjectStorageEndpoints.cs:20-52`).
2. Verified: `AwsS3ObjectUrlPresigner.CreatePresignedUrl` builds `GetPreSignedUrlRequest { BucketName, Key, Verb, Expires, Protocol }` only; `HttpVerb` is mapped for `PUT` and `GET`, anything else throws `ArgumentOutOfRangeException` (`satellites/Nx.Sidecar/Storage/AwsS3ObjectUrlPresigner.cs:54-74`). One `AmazonS3Client` is built against `S3PublicEndpoint ?? S3Endpoint` (lines 23-51). The existing test `UnknownMethod_Throws` uses `"DELETE"` as the unknown method (`tests/satellites/Nx.Sidecar.Tests/AwsS3ObjectUrlPresignerTests.cs:59-63`), so it must change to `"POST"`.
3. Verified: the ticket signer only accepts `Method` equal to `PUT` or `GET` and encodes `Method|org|object|key|contentType|size|expiry` (`server/Nx.Infrastructure/Storage/HmacKeccakStorageTicketSigner.cs:89-96,123-126`). Content type and size are already in the signed payload.
4. Verified: `StorageService.RequestUploadAsync` stores `ContentType`/`SizeBytes` on the pending row and signs a `PUT` ticket (`server/Nx.Application/Storage/StorageService.cs:128-162`); `TryValidateUploadRequest` enforces the caps with the `MaxProfileImageBytes` (10 MB) / `MaxChatAttachmentBytes` (50 MB) constants and normalizes the type, falling back to `application/octet-stream` / `image/png` (`server/Nx.Domain/Storage/StorageDomainPolicy.cs:17-80`). The normalized value may differ from what the client picked, so the client must be told which `Content-Type` to send.
5. Verified: `CompleteUploadAsync` only calls `_objectStore.CommitObjectAsync(...)`; `CommitPendingObject` requires `status = 1`, so a repeated commit returns `false` -> `OpStatus.NotFound` (`StorageService.cs:174-198`, `server/Nx.Infrastructure/Persistence/StorageSql.cs:24-29`).
6. Verified: `RequestDownloadAsync` loads the record, checks `Committed`, authorizes, and signs a `GET` ticket from the record (`StorageService.cs:200-279`); `StorageObjectRecord` has no ETag (`server/Nx.Domain/Storage/StorageObjectRecord.cs`). The host owns no S3 credentials: they exist only in `NX_S3_*` of the sidecar and connector-zalo (`deploy/docker-compose.yml` host service environment has `NX_SIDECAR_PUBLIC_URL` and the ticket secret only). `HostOptions.SidecarPublicUrl` defaults to `http://localhost:57301` (`server/Nx.Host/Configuration/HostOptions.cs:43,92`).
7. Verified: the only client of presign is `app/Nx.Shell/Services/SidecarStorageHttpClient.cs`; it sends the PUT with `content.Headers.ContentType` parsed from the **picked file's** type, not the server-normalized one (lines 35-62, 114-135); the response record `SidecarPresignResponse(Url, Method, ExpiresAtUnixMs)` is declared in `app/Nx.Shell/Serialization/SidecarClientJsonContext.cs:11-14`. `git grep "storage/presign" origin/master` shows no other consumer.
8. Verified: omnichannel media is re-hosted by the Zalo connector straight into S3 and inserted as committed `storage_object` rows with `uploader_id NULL` (`OmnichannelSql.InsertOmniMediaObject`, `OmnichannelSql.cs:339`). Those rows will have `etag IS NULL`, and the download re-check must be skipped for `etag IS NULL`.
9. Suspected (resolve in Task 2, record the result in the PR body): (a) `GetPreSignedUrlRequest.ContentType` is included in `X-Amz-SignedHeaders=...content-type...` by `AWSSDK.S3` `4.1.100.1` (`Directory.Packages.props`); (b) `HttpVerb.HEAD` and `HttpVerb.DELETE` exist and presign correctly; (c) SeaweedFS `chrislusf/seaweedfs:4.58` validates a signed `content-type` and answers presigned HEAD/DELETE; (d) the SDK offers no supported way to sign `Content-Length` into a presigned PUT. The local NuGet cache has no `AWSSDK.S3`, so none of this was inspected.
10. Verified: sidecar tests already run presigned PUT/GET round trips against SeaweedFS with Testcontainers (`tests/satellites/Nx.Sidecar.Tests/AwsS3ObjectUrlPresignerS3CompatTests.cs:22-65`: image `chrislusf/seaweedfs:4.58`, `s3.json` identity file, bucket created with retry because the S3 port opens before the filer is ready). Reuse that setup verbatim.
11. Verified: `StorageService` is constructed in production at `server/Nx.Host/Program.cs:90-97` and in tests at `StorageAndManagementTests.cs:61,298,313,344,346,378` (`git grep -n "new StorageService(" ` finds only Program.cs; the tests use `StorageService x = new(`).

## Tasks

**Step 0:** `git fetch origin master`; re-read every file in Declared paths from `origin/master`. If a Finding is no longer true, stop and open a `blocked` issue.

1. **Domain policy** (`StorageDomainPolicy.cs`, `StorageObjectRecord.cs`):
   - Add `public static long MaxBytesFor(StorageObjectPurpose purpose)` returning `MaxChatAttachmentBytes` for `ChatAttachment` and `MaxProfileImageBytes` otherwise; make `TryValidateUploadRequest` use it (behavior unchanged).
   - Add `public static readonly TimeSpan UploadMutableWindow = TicketLifetime * 2 + TimeSpan.FromSeconds(60);`
   - Add `public static bool ContentTypeMatches(string? expected, string? actual)`: compare only the media type before `;`, trimmed, `StringComparison.OrdinalIgnoreCase`; both must be non-empty.
   - Add `public static bool IsInlineSafe(string? contentType)`: true only for `image/png`, `image/jpeg`, `image/gif`, `image/webp` (same comparison rules).
   - `StorageObjectRecord`: add `public string? ETag { get; init; }` (XML doc: "Strong ETag recorded at commit, without quotes; `null` for rows not uploaded through a presigned PUT, such as re-hosted omnichannel media.").
   - `StoragePresignTicket.Method` doc: `PUT`, `GET`, `HEAD` or `DELETE`; `HEAD`/`DELETE` are signed by the host only for its own verification calls.

2. **Presigner** (`IObjectUrlPresigner.cs`, `AwsS3ObjectUrlPresigner.cs`):
   - Replace the interface method by `string CreatePresignedUrl(string method, string objectKey, DateTimeOffset nowUtc, TimeSpan lifetime, string? contentType = null, bool forceAttachment = false);` (default parameters keep the existing call shapes in tests).
   - Support `PUT`, `GET`, `HEAD`, `DELETE`. For `PUT` set `request.ContentType = contentType` when non-empty. For `GET` with `forceAttachment` set `request.ResponseHeaderOverrides.ContentDisposition = "attachment"`.
   - Add an optional constructor parameter `string? internalEndpoint = null` to the public constructor and pass `options.S3Endpoint` from the internal one. Keep two `AmazonS3Client`s (public and internal, dispose both). `HEAD` and `DELETE` are presigned with the **internal** client and the internal endpoint's protocol; `PUT`/`GET` with the public one. When `internalEndpoint` is null both use the public client.
   - Time-boxed probe (30 minutes of work at most): try to sign `Content-Length` into the PUT (for example through `request.Headers`). Keep it only if the new SeaweedFS test `PresignedPut_BodyLongerThanSignedLength_IsRejectedByS3` passes; otherwise remove the attempt, leave a one-line code comment "S3 presign cannot bind Content-Length; the commit-time HEAD is the size authority", and say so in the PR body.

3. **Presign endpoint** (`PresignEndpoints.cs`, `PresignResponse.cs`, `Logging.cs`):
   - Pass `ticket.ContentType` for `PUT` and `forceAttachment: !StorageDomainPolicy.IsInlineSafe(ticket.ContentType)` for `GET`.
   - Add `[property: JsonPropertyName("contentType")] string? ContentType = null` to `PresignResponse`, set to `ticket.ContentType` for `PUT` responses only (`null` otherwise; the sidecar JSON context is source generated, keep it so).
   - Log `HEAD`/`DELETE` issuance with the existing `PresignUrlIssued` message (ids and method only). In the dev-local branch (no S3 configured, `Development` only) return the local URL for every method.
   - `LocalObjectStorageEndpoints.cs` (dev only): on `PUT` reject with `400` when the request `Content-Type` does not satisfy `ContentTypeMatches(ticket.ContentType, ...)` or `Content-Length` differs from `ticket.SizeBytes`; add `MapMethods(..., ["HEAD"])` returning `Content-Length` (file length), `Content-Type` (ticket's) and `ETag` (`"<length>-<last-write-ticks>"`) for a `HEAD` ticket, and `DELETE` for a `DELETE` ticket (idempotent `204`). Keep the `organizationId`/`objectId` match checks of the existing handlers.

4. **Ticket signer** (`HmacKeccakStorageTicketSigner.cs`): accept `PUT`, `GET`, `HEAD`, `DELETE` in `TryVerify`; add a test below. Format unchanged.

5. **Inspector port and adapter.**
   - `server/Nx.Abstractions/Storage/IStoredObjectInspector.cs`: `public sealed record StoredObjectInfo(long SizeBytes, string ContentType, string ETag);` `public sealed class StoredObjectInspectionException(string message, Exception? inner = null) : Exception(message, inner);` and `public interface IStoredObjectInspector { Task<StoredObjectInfo?> StatAsync(StorageObjectRecord record, CancellationToken ct = default); Task DeleteAsync(StorageObjectRecord record, CancellationToken ct = default); }`. `StatAsync` returns `null` when the object does not exist and throws `StoredObjectInspectionException` when storage or the sidecar is unreachable or answers unexpectedly. `DeleteAsync` is idempotent and best effort (throws only `StoredObjectInspectionException`).
   - `server/Nx.Infrastructure/Storage/SidecarStoredObjectInspector.cs` (`public sealed class`, ctor `(HttpClient http, IStorageTicketSigner signer, string sidecarBaseUrl, TimeProvider time)`): sign a ticket `Method = "HEAD"` or `"DELETE"` for the record (org, object id, key, content type, size, `ExpiresAtUnixMs = now + TicketLifetime`), `POST {sidecarBaseUrl}/storage/presign` with body `{"ticket":"..."}`, read `{"url":...}`, then send `HEAD`/`DELETE` to that URL. `HEAD` 200 -> `StoredObjectInfo(Content-Length, Content-Type, ETag trimmed of quotes and a `W/` prefix)`; `HEAD` 404 -> `null`; any other status, timeout or `HttpRequestException` -> `StoredObjectInspectionException` (message has the status code only). `DELETE` 2xx or 404 -> success.
   - `SidecarInspectorJsonContext.cs`: source-generated `JsonSerializerContext` with the two private request/response records (camelCase, no reflection). No `System.Security.Cryptography` anywhere in `server/` (the signer already uses Nalix).
   - `server/Nx.Host/Configuration/HostOptions.cs`: add `string? SidecarInternalUrl` read from `NX_SIDECAR_INTERNAL_URL`. `deploy/.env.example`: add one commented line documenting it ("URL the host uses to reach the sidecar for commit-time object checks; defaults to `NX_SIDECAR_PUBLIC_URL`"). Do not edit the compose files.
   - `server/Nx.Host/Program.cs`: create one `HttpClient { Timeout = TimeSpan.FromSeconds(10) }`, construct `SidecarStoredObjectInspector` with `options.SidecarInternalUrl ?? options.SidecarPublicUrl`, and pass it to `StorageService` (parameter order below).

6. **Persistence** (`StorageSql.cs`, `PostgresStorageObjectStore.cs`, `IStorageObjectStore.cs`, migration):
   - Migration: `ALTER TABLE storage_object ADD COLUMN IF NOT EXISTS etag text NULL;` (idempotent, header comment like `0009`, no DML because of forced RLS).
   - `StorageSql.GetObjectById` and the reader (`ReadStorageObjectAsync`) read `etag` (append it as the last column and read it with the file's nullable helper); `CommitPendingObject` becomes `SET status = 2, committed_at = $4, etag = $5 ... RETURNING id`.
   - `IStorageObjectStore.CommitObjectAsync(organizationId, objectId, uploaderId, committedAtUtc, string eTag, ct)` (new `eTag` parameter after `committedAtUtc`); update `InMemoryStorageObjectStore` to store it. `OmnichannelSql.GetMediaObject` and `InsertOmniMediaObject` are **not** edited (their rows keep `etag NULL`); confirm `StorageObjectRecord` mapping there still compiles without the new property being required.

7. **`StorageService`** (constructor gains `IStoredObjectInspector objectInspector` as the parameter right after `IStorageTicketSigner ticketSigner`; update Program.cs and the six test sites):
   - `CompleteUploadAsync` after the existing caller checks:
     1. `record = await _objectStore.GetObjectAsync(...)`; `null` or `record.UploaderId != context.MemberId` -> `OpStatus.NotFound`.
     2. `record.Status == Committed` -> `OpStatus.Ok` (idempotent, no bucket call).
     3. `info = await _objectInspector.StatAsync(record, ct)`, catching `StoredObjectInspectionException` -> `OpStatus.Unavailable` (log a warning with ids only; the row stays pending so the client can retry the commit).
     4. `info is null` -> `OpStatus.Conflict` (bytes not uploaded yet).
     5. Reject when `info.SizeBytes != record.SizeBytes`, or `info.SizeBytes > StorageDomainPolicy.MaxBytesFor(record.Purpose)`, or `!StorageDomainPolicy.ContentTypeMatches(record.ContentType, info.ContentType)`: call `DeleteAsync` (catch and log `StoredObjectInspectionException`) and return `OpStatus.Invalid`. The row stays pending.
     6. `committed = await CommitObjectAsync(..., info.ETag, ct)`; if `false`, re-read the record and return `OpStatus.Ok` when it is now committed by the same uploader (lost race), else `OpStatus.NotFound`.
   - `RequestDownloadAsync`: after the record passes the existing authorization checks and before signing the GET ticket, when `record.ETag is not null` and `record.CommittedAt is not null` and `_time.GetUtcNow() < record.CreatedAt + StorageDomainPolicy.UploadMutableWindow`: `info = await StatAsync(...)` (inspection exception -> `OpStatus.Unavailable`); `info is null` or `info.ETag != record.ETag` or `info.SizeBytes != record.SizeBytes` -> `OpStatus.NotFound` plus a warning log with ids only (never the file name). Otherwise unchanged. Records with `ETag is null` skip the check.
   - Logging uses `ILogger` only if the class already has one; otherwise add an optional `ILogger<StorageService>? logger = null` as the **last** parameter and use `LoggerMessage` source generation.

8. **Client** (`SidecarStorageHttpClient.cs`, `SidecarClientJsonContext.cs`): add `[property: JsonPropertyName("contentType")] string? ContentType = null` to `SidecarPresignResponse`; `RequestPresignedUrlAsync` returns the URL and the content type; `UploadAsync` sends `Content-Type` equal to the server-provided value when present and falls back to the caller's value only when absent (older sidecar). Keep the signature of `UploadAsync` compatible for existing callers (`WorkspaceObjectTransferService.cs`).

9. **Tests** (exact names; all use the repository's existing xUnit/NSubstitute/Testcontainers style):
   - `tests/server/Nx.Server.TestDoubles/InMemoryStoredObjectInspector.cs`: configurable fake (`Put(record, size, contentType, eTag)`, `Remove`, `FailWith`, records deleted keys).
   - `StorageCommitVerificationTests` (in `Nx.Application.Tests`):
     `Commit_SizeMatchesAndTypeMatches_CommitsAndRecordsETag`, `Commit_ObjectLargerThanDeclared_DeletesObjectAndReturnsInvalid_RowStaysPending`, `Commit_ObjectSmallerThanDeclared_ReturnsInvalid`, `Commit_DeclaredSizeOverCap_IsStillRejectedByCap` (record with size above `MaxBytesFor`, object equal to it), `Commit_ContentTypeMismatch_DeletesObject`, `Commit_ContentTypeDifferingOnlyByCaseOrParameters_Passes`, `Commit_ObjectMissing_ReturnsConflict`, `Commit_InspectorUnavailable_ReturnsUnavailable_AndStaysPending`, `Commit_Twice_BySameUploader_ReturnsOkAndDoesNotCallBucketAgain`, `Commit_ByAnotherMember_ReturnsNotFound`, `Commit_ByAnotherOrganization_ReturnsNotFound`, `Download_WithinMutableWindow_ETagChanged_ReturnsNotFound`, `Download_WithinMutableWindow_ETagUnchanged_ReturnsOk`, `Download_AfterMutableWindow_DoesNotCallInspector`, `Download_RecordWithoutETag_DoesNotCallInspector`.
   - `PostgresStorageObjectEtagIntegrationTests` (Testcontainers PostgreSQL, same setup as `PostgresOmnichannelStoreIntegrationTests`): `Commit_PersistsETag_AndGetObjectReturnsIt`, `SecondCommit_ReturnsFalse_AndKeepsFirstETag`, `Commit_ForOtherOrganization_ReturnsFalse`.
   - Sidecar unit: `AwsS3ObjectUrlPresignerTests`: change `UnknownMethod_Throws` to use `"POST"`; add `PutUrl_SignsContentType` (the query `X-Amz-SignedHeaders` contains `content-type`), `HeadAndDeleteUrls_UseInternalEndpointHost`, `GetUrl_WithForceAttachment_CarriesResponseContentDisposition`. `PresignEndpointTests` (they run without S3 configured): add `HeadTicket_IssuedByHostSigner_IsAcceptedInDevelopmentFallback` only if the fallback path is reachable in the existing harness, plus `PutResponse_CarriesTicketContentType` using a fake `IObjectUrlPresigner`.
   - Signer: extend the existing signer tests (find them with `git grep -l HmacKeccakStorageTicketSigner origin/master -- tests`; if none exist create `tests/server/Nx.Application.Tests/StorageTicketSignerTests.cs` and add it to Declared paths in the PR) with `TryVerify_AcceptsHeadAndDelete_RejectsUnknownMethod`.
   - SeaweedFS (new file `PresignedUploadEnforcementS3CompatTests`, same container setup as `AwsS3ObjectUrlPresignerS3CompatTests`, `[Trait("Category", "Integration")]`): `PresignedPut_WithSignedContentType_SucceedsWithSameHeader`, `PresignedPut_WithDifferentContentType_IsRejectedByS3`, `PresignedHead_ReturnsSizeTypeAndETag_ThroughInternalEndpoint`, `PresignedDelete_RemovesObject_AndHeadThenReturns404`, `OversizedObject_IsDetectedByInspectorAndDeleted` (use `SidecarStoredObjectInspector` against an in-process sidecar app started like `PresignEndpointTests.StartAsync` with an `AwsS3ObjectUrlPresigner`, PUT a body larger than the ticket's `SizeBytes` using the signed content type, assert `StatAsync` reports the real size, `DeleteAsync` removes it), `PostCommitOverwrite_ChangesETag` (PUT twice with the still-valid URL, assert the two ETags differ so the download re-check would trigger), and the probe test `PresignedPut_BodyLongerThanSignedLength_IsRejectedByS3` only if the Content-Length probe in Task 2 succeeded. If SeaweedFS rejects presigned HEAD/DELETE, stop and open a `blocked` issue; do not weaken the tests.
   - Client: `SidecarStorageHttpClientUploadTests` (`tests/app/Nx.UI.Tests`): with a stub `HttpMessageHandler` returning `{"url":"http://s3.test/o","method":"PUT","expiresAtUnixMs":1,"contentType":"image/png"}` for the presign call, `UploadAsync(..., contentType: "image/jpeg", ...)` sends the PUT with `Content-Type: image/png`; and when the response has no `contentType`, it sends the caller's value.

## Constraints

- Skills: `identity-and-deployment`, `csharp-aot`, `do-not-do`, `testing`, `review-gates`, `omnichannel` (omni media rows are `etag NULL` and must keep working), `nalix-core` not needed (no packet change).
- No new HTTP endpoint on the sidecar; `/storage/presign` is the only entry. No wire packet, opcode or contract field is added or changed; `wire-manifest.v1.txt` is untouched (the commit reply is an existing `OpStatus`; new values returned are existing members `Invalid`, `Conflict`, `Unavailable`).
- AOT: source-generated JSON only, no reflection, no EF. `server/` must not reference `System.Security.Cryptography`; `HttpClient` is fine. Explicit types (no `var`), `this.` on instance members where the file does, 2-line PPN Systems header on new files, `LoggerMessage` source generation, no `Nx`/`Nalix` type prefixes. Every SQL statement keeps `organization_id`.
- Never log file names, content types of a user or object keys with user text; log organization id, object id, status code and fixed reason codes only.
- The most plausible wrong fixes: (a) trusting the client-declared size/type at commit without a HEAD; (b) giving the host S3 credentials or adding a `/storage/stat` endpoint; (c) presigning HEAD against the **public** endpoint (hairpin through the CDN) or returning an internal-endpoint URL for a `PUT`/`GET` ticket; (d) comparing content types as raw strings (parameters such as `; charset=...`); (e) comparing quoted/weak ETags with unquoted ones; (f) applying the ETag download check forever (every download would then call S3); (g) failing open when the inspector is unreachable (the commit must return `Unavailable`, never commit unverified); (h) treating SVG as inline-safe.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. The `HttpClient` timeout of 10 s is part of the design: a hung sidecar must not hold a Nalix handler indefinitely.

## Definition of done

- [ ] `CompleteObjectUpload` for an object whose bucket size differs from the declared size, exceeds `MaxBytesFor(purpose)` (10 MB avatars/covers, 50 MB attachments) or whose content type differs returns `OpStatus.Invalid`, the object is deleted through the `DELETE` ticket and the row stays `Pending` (`StorageCommitVerificationTests.Commit_ObjectLargerThanDeclared_DeletesObjectAndReturnsInvalid_RowStaysPending`, `Commit_ContentTypeMismatch_DeletesObject`).
- [ ] A second `CompleteObjectUpload` by the same uploader returns `OpStatus.Ok` without any bucket call; by another member or organization returns `OpStatus.NotFound` (`Commit_Twice_BySameUploader_ReturnsOkAndDoesNotCallBucketAgain`, `Commit_ByAnotherMember_ReturnsNotFound`, `Commit_ByAnotherOrganization_ReturnsNotFound`).
- [ ] When the inspector throws, commit returns `OpStatus.Unavailable` and the row is still `Pending` (`Commit_InspectorUnavailable_ReturnsUnavailable_AndStaysPending`).
- [ ] The committed row stores the ETag; a download within `UploadMutableWindow` of `CreatedAt` whose bucket ETag changed returns `OpStatus.NotFound`; after the window, or for `etag IS NULL` rows, no bucket call is made (`Download_WithinMutableWindow_ETagChanged_ReturnsNotFound`, `Download_AfterMutableWindow_DoesNotCallInspector`, `Download_RecordWithoutETag_DoesNotCallInspector`, `PostgresStorageObjectEtagIntegrationTests.Commit_PersistsETag_AndGetObjectReturnsIt`).
- [ ] Against SeaweedFS: a presigned PUT with the signed `Content-Type` succeeds and with another type fails; presigned HEAD returns the real size, type and ETag; presigned DELETE removes the object (`PresignedUploadEnforcementS3CompatTests.*` above). Results of the Content-Length and `HEAD`/`DELETE` probes (Finding 9) are written in the PR body, including "Content-Length not bindable" if so.
- [ ] `/storage/presign` for a `PUT` ticket returns `contentType` equal to the ticket's; GET URLs for non-png/jpeg/gif/webp objects carry `response-content-disposition=attachment` (`PresignEndpointTests.PutResponse_CarriesTicketContentType`, `AwsS3ObjectUrlPresignerTests.GetUrl_WithForceAttachment_CarriesResponseContentDisposition`).
- [ ] The Shell client sends the server-provided `Content-Type` (`SidecarStorageHttpClientUploadTests`).
- [ ] The migration number is the lowest free one at or above `0011`, applies to an empty database and re-applies without error; `SqlTenantIsolationGuardTests` still passes.
- [ ] No file outside `Declared paths` changed; `git diff origin/master --stat -- tests/contracts` is empty.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially. Never run dotnet build/test in parallel; target .csproj files directly.
$p = '-p:EnableSourceLink=false', '-p:EnableSourceControlManagerQueries=false'
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release @p
dotnet build server/Nx.Host/Nx.Host.csproj -c Release @p
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release @p
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release @p
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal @p
# AOT publish of the sidecar must stay warning-free (adds a second S3 client and a response field):
dotnet publish satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release -r linux-x64 @p
```

The SeaweedFS and PostgreSQL tests need Docker (Testcontainers). If Docker is unavailable, run the unit tests, say so in the PR, and do not mark the integration items done.

## Out of scope

- Bucket lifecycle rules for abandoned pending uploads, antivirus/MIME sniffing of the bytes, image dimension re-verification, per-organization quotas.
- Copying objects to a final key, presigned POST policies, a new sidecar `stat` endpoint, giving the host S3 credentials, changing `TicketLifetime`.
- The omnichannel media re-hosting path (it uses its own limits and credentials) and `ZaloMediaRehoster`.
- Any wire contract change, `wire-manifest.v1.txt`, compose files other than the single commented line in `deploy/.env.example`, `Directory.Packages.props` (do not bump `AWSSDK.S3`).
- Owner follow-up, not part of this prompt: add `NX_SIDECAR_INTERNAL_URL` to `deploy/docker-compose.yml` once the sidecar container port is confirmed.
