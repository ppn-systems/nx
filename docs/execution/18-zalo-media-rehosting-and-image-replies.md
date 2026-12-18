# 18 — Zalo media: re-host inbound attachments and avatars to private S3, send image replies

> **Type:** feat
> **Scope:** `satellites/Nx.Connector.Zalo` media + `server/omnichannel` attachments (shared: SQL migrations, storage contracts, host composition)
> **Depends on:** 9, 11, 17, 24
> **Renamed by prompt 24:** omnichannel contract types no longer carry the `Omni` prefix (e.g. `OmniConversationWire` → `ConversationWire`, `OmniMessageWire` → `ChannelMessageWire`); `SendOmniQuotedReply`/`SendOmniQuotedReplyReply` are gone (use `SendReply.QuotedMessageId`), replies to `SendReply`/`AddInternalNote` are `PostMessageReply`, `OmniQuickReplyTemplate` is `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs`, and Domain uses the contract enums directly. Read `.agents/skills/omnichannel/reference/contract-names.md` and translate every contract name in this prompt through it.
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0008_omnichannel_media.sql`
> - `contracts/Nx.Contracts.Storage/StorageObjectPurpose.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `server/Nx.Domain/Storage/**`
> - `server/Nx.Application/Storage/**`
> - `server/Nx.Domain/Omnichannel/**`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore*.cs`
> - `server/Nx.Infrastructure/Omnichannel/**`
> - `server/Nx.Application/Omnichannel/OmnichannelService*.cs`
> - `server/Nx.Host/Omnichannel/**`
> - `satellites/Nx.Connector.Zalo/**`
> - `Directory.Packages.props`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`
> - `tests/server/Nx.Application.Tests/Omnichannel*Tests.cs`
> - `tests/server/Nx.Application.Tests/Storage*Tests.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `deploy/docker-compose.yml`
> - `deploy/.env.example`
> - `docs/deploy/**`
> - `.agents/skills/omnichannel/reference/zalo-personal.md`
> - `docs/execution/18-zalo-media-rehosting-and-image-replies.md`
> - Coordinator amendment (issue #59):
> - `server/Nx.Host/Program.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresStorageObjectStore.cs`
> - `server/Nx.Application/**` (only the callers of `IStorageObjectStore.GetObjectAsync` named below)
> - `tests/server/Nx.Host.Tests/OmnichannelInboundMediaTests.cs`
> - `tests/server/Nx.Application.Tests/**`
>
> **Coordinator decision (issue #59):** (1) pass `OmniMediaAccess` to `StorageService` in `Program.cs`. (2) `PostgresStorageObjectStore` reads a NULL `uploader_id` without throwing (`default(MemberId)`); in addition every caller that accepts a client-supplied object id for a member upload (`RoomMessagingService`, the quick-reply service, `MemberAccountService`, `RoomModerationService`) rejects an object whose kind is `OmniMedia` with `Invalid` before any ownership check, with one test per caller; an `OmniMedia` object is never attachable to an internal chat message, avatar or quick reply by id. (3) add `OmnichannelInboundMediaTests` covering V1 text, V1 legacy URL attachment, V2 with a committed OmniMedia object, and V2 with a foreign-organization or missing object (placeholder kept).

## Context

After prompts 9 and 12, inbound Zalo photos, files, videos and voice notes arrive as a `"[chat.photo]"` placeholder body. Outbound replies with an attachment are refused: the Host refuses them, and the connector fails `attachment_not_supported_yet`. Contact avatars are empty. Pancake shows customer images and files inline and lets agents send images, including through quick replies.

The omnichannel skill requires provider media to be **re-hosted** in Nx's private S3 bucket. Zalo CDN URLs expire and leak, so they are never shown to clients. This prompt makes the connector download inbound attachments and avatars and upload them with AWSSDK.S3 (as in prompt 11). The Host links them as `storage_object` rows. Agents can then send image replies, including quick-reply images from prompt 16.

## Findings

- Verified: `ZaloAttachment(Url, FileName, Type)`, where `Type` is the msgType (`chat.photo`, `chat.gif`, `chat.video.msg`, `share.file`, `chat.voice`); outbound `SendAttachmentAsync(session, threadId, type, byte[] fileBytes, fileName, caption?, ct)` / `SendImageAsync` are **image only**; video/file outbound are "not exposed on the public facade — verify in Zalo.Net source" — `.agents/skills/omnichannel/reference/zalo-personal.md` (API table, inbound fields).
- Verified: `ZaloInboundPayload` (V = 1) carries `Attachments[] (Url, FileName, Type)` and is shared in `server/Nx.Infrastructure/Omnichannel/` — `docs/execution/9-zalo-connector-satellite.md:46-48`. The Host rejects unknown `V` as `unsupported_payload_version`, so bump to `V = 2` and make the Host accept both.
- Verified: S3 settings `NX_S3_ENDPOINT, NX_S3_BUCKET, NX_S3_REGION, NX_S3_ACCESS_KEY, NX_S3_SECRET_KEY, NX_S3_FORCE_PATH_STYLE` and the AWSSDK.S3 client pattern — `docs/execution/11-sidecar-s3-awssdk.md:23,33`.
- Verified: object keys are built server-side as `<org:N>/<folder>/<objectId:N>` by `StorageDomainPolicy.BuildObjectKey`; purposes are `UserAvatar = 1 … ChatAttachment = 4`; `IsValidCommittedObject` checks status and purpose — `server/Nx.Domain/Storage/StorageDomainPolicy.cs:82-110`, `contracts/Nx.Contracts.Storage/StorageObjectPurpose.cs`.
- Verified: `storage_object(organization_id, id, uploader_id NOT NULL FK member, room_id NULL, purpose, object_key, original_file_name, content_type, size_bytes, image_width, image_height, status, …)` — `0001_initial_schema.sql:358-375`. Connector-created objects have no human uploader, so `uploader_id` needs a nullable path or a system member. **Prefer making `uploader_id` nullable** for the new purposes, with a CHECK.
- Verified: `omni_message` holds one attachment (`attachment_object_id`, file name, content type, size) — `0002_omnichannel.sql`.
- Suspected: `RequestObjectDownload` authorizes by purpose and room membership. A new purpose needs its own rule: the caller has `omnichannel.conversation.read` and can see a conversation referencing the object, or the contact with that avatar. Read `server/Nx.Application/Storage/**` first.

## Tasks

1. **Contracts:** append `OmniMedia = 5` to `StorageObjectPurpose` (additive enum value; the manifest changes only if enum values are listed — then append). The client never uploads with this purpose: the server refuses `RequestObjectUpload` for `OmniMedia`. Agents upload outbound images as `ChatAttachment` with no room.
2. **Migration `0008_omnichannel_media.sql`:**
   - `storage_object.uploader_id DROP NOT NULL` + `CHECK (uploader_id IS NOT NULL OR purpose = 5)`.
   - `omni_contact ADD avatar_source_hash text NULL`, to avoid re-uploading the same avatar.
   - `omni_inbound_event` unchanged.
   - Idempotent.
3. **Connector media pipeline** `satellites/Nx.Connector.Zalo/Media/`:
   - `ZaloMediaDownloader`, built on `HttpClient`.
     - HTTPS only.
     - Host must match an allowlist of Zalo CDN suffixes (`zadn.vn`, `zdn.vn`, `zalo.me`, `zaloapp.com`; configurable via `NX_ZALO_MEDIA_HOST_SUFFIXES`), checked on every redirect hop.
     - Never follows redirects to private or loopback IPs (SSRF guard: resolve and reject RFC1918, loopback, link-local).
     - Size cap `NX_ZALO_MEDIA_MAX_BYTES` (default 25 MB), streamed; timeout 30 s.
     - Content-type sniffed from magic bytes for images (`jpeg`, `png`, `gif`, `webp`); others are `application/octet-stream`, with the file-name extension kept.
   - `S3MediaUploader`: AWSSDK.S3 `PutObjectAsync` to key `BuildObjectKey(org, OmniMedia, newId)` (reuse the same format; do not reference `Nx.Domain` if the architecture forbids it — duplicate the 1-line format with a test asserting equality), with server-side encryption header if `NX_S3_SSE` is set. Then insert the `storage_object` row (`purpose = 5`, `status = 2 committed`, `uploader_id NULL`, image width and height if cheaply known, else 0) in the same org DB session.
   - Inbound mapping: for each attachment, download and upload before writing `omni_inbound_event`. The payload becomes `V = 2` with `Attachments[] (ObjectId, FileName, ContentType, SizeBytes, Type)` and **no URL**. A download failure keeps the event with `ObjectId = Guid.Empty` and `Type` kept, so the Host shows a placeholder. Never block the listener: run media work on a bounded per-account channel (capacity 64) and keep message order per thread.
   - Avatars:
     - on first sight of a contact, or every 7 days, call `GetUserInfoAsync`;
     - hash the avatar URL path (SHA-256 is allowed in satellites) and compare with `avatar_source_hash`;
     - when it changed, download, upload, and set `omni_contact.avatar_object_id` + hash through a store method.
   - Outbound images (replaces the `attachment_not_supported_yet` failure):
     - when a job's message has an attachment, `GetObjectAsync` from S3 (≤ 25 MB) and send it with `SendImageAsync` / `SendAttachmentAsync`, using the message body as caption;
     - for non-image content types, fail with `attachment_kind_not_supported`, unless the Zalo.Net source in the referenced package version exposes a file/video send — then implement it and note the API in the skill;
     - store the returned `MsgId` and `CliMsgId`.
   - Configuration: add `NX_S3_*` to the connector service in `deploy/docker-compose.yml`, `deploy/.env.example` and `docs/deploy/**` (secrets vs vars table). Add the AWSSDK.S3 package reference (version already central from prompt 11; add to `Directory.Packages.props` only if absent).
4. **Host / server:**
   - The inbound worker accepts payload `V = 1` and `V = 2`. For `V = 2` with `ObjectId != Empty`, it verifies the object exists in the org with purpose 5, then sets the message attachment fields. The body is the text, or empty for pure media; the placeholder stays only when the object is missing.
   - `SendOmniReply` / quick replies: accept `AttachmentObjectId` when it is a committed `ChatAttachment` (any uploader in the org) or `OmniMedia` object of the org with content type `image/*`. Otherwise `OpStatus` invalid. The body may be empty when an attachment is present.
   - Storage download authorization for `OmniMedia`: `omnichannel.conversation.read` and (the object is referenced by a message in a conversation visible to the caller, or is the avatar of a contact the caller can see). Upload requests with `OmniMedia` are refused.
   - Store methods: `SetContactAvatarAsync(org, contactId, objectId, sourceHash)`, `GetOutboundAttachmentAsync(org, jobId)`. SQL lives in `OmnichannelSql.cs`, with integration tests.
5. **Tests:**
   - Connector (`tests/satellites/Nx.Connector.Zalo.Tests`):
     - SSRF guard: rejects `http://`, non-allowlisted hosts, redirects to `127.0.0.1` / `10.x`, oversize bodies;
     - payload V2 never contains a URL;
     - upload key format equals `StorageDomainPolicy.BuildObjectKey`;
     - an outbound image job calls the image send with the bytes from S3 (fake);
     - a non-image job fails `attachment_kind_not_supported`;
     - an unchanged avatar hash does not re-upload;
     - MinIO integration (`Testcontainers.Minio`, `Category=Integration`): upload, then the object exists with the expected key.
   - Server: V1 and V2 payloads are both processed; a V2 object of another org is ignored (placeholder); reply with a foreign-org object is refused; `OmniMedia` upload refused; download allowed only with visibility.
   - Update `BaselineSchemaMigrationTests`.
6. **Skill** `zalo-personal.md`: document the re-hosting pipeline, payload V2, allowlist/SSRF rules, and the outbound media capability actually supported.

## Constraints

- `AGENTS.md`:
  - satellites talk to the Host only via PostgreSQL;
  - S3 buckets are private with short-lived presigned URLs, and provider URLs never reach clients;
  - Native AOT for the connector and Host;
  - `System.Security.Cryptography` is allowed in satellites only.
- `omnichannel`:
  - exactly-once: media upload before the event insert may leave an orphan object if the insert dedupes, which is acceptable; never two messages;
  - derived effects only when `Created`;
  - notes never carry outbound media.
- Privacy: never log URLs (they contain tokens), file names, or captions. Logs carry ids, sizes and types.
- Plausible wrong fixes:
  - passing the Zalo CDN URL through to the client;
  - downloading media inside the Host (the Host must never reach Zalo);
  - making `uploader_id` nullable for all purposes.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] An inbound Zalo photo becomes a message with an `OmniMedia` object in S3, and no Zalo URL is stored in `omni_inbound_event` or sent on the wire.
- [ ] An agent can send an image reply that reaches the connector's image send (test with fake client).
- [ ] SSRF guard tests pass; avatar re-hosting dedupes by hash.
- [ ] `dotnet publish` for `Nx.Host` and `Nx.Connector.Zalo` (`-r linux-x64`) succeed with 0 warnings; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
```

## Out of scope

- Quote reply, recall, reactions, typing/seen (prompt 19).
- Video transcoding, thumbnails, virus scanning, media retention jobs.
- Group threads, stickers as images (stickers stay placeholders).
