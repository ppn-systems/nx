# Channel adapter contract

> **Superseded:** the capability model below is superseded by `ChannelCapabilitiesTable` and the connector capability interfaces (prompts 301 and 302). The `[Flags] ChannelCapabilities` enum and `IChannelAdapter.Capabilities` shown here are illustrative only and must not be implemented.

The seam between the omnichannel domain and each provider. One implementation per channel kind (`ZaloPersonal` in `satellites/Nx.Connector.Zalo`, `FacebookMessenger` in `satellites/Nx.Connector.Messenger`; later `ZaloOa`). Domain/application code in `server/Nx.{Domain,Application,Handlers,Host}` never references provider SDKs and communicates with the satellites via PostgreSQL inbox/outbox tables + `LISTEN/NOTIFY` (+ periodic sweep). Names below are the intended contract — shape is binding, exact member names may be refined in code review.

## Rules

- Adapters are **stateless façades over per-account runtime state** held by an `IChannelAccountRuntime` (one per connected channel account). The runtime owns the provider client/connection and its lifecycle; the adapter owns normalization and send mapping.
- Adapters **never touch Nx tables directly** except through the injected repositories they are given (credentials store, media store). They return normalized records; the pipeline persists.
- Every async member takes a `CancellationToken`; caller cancellation propagates as `OperationCanceledException` (never wrapped).
- Provider exceptions are mapped to `ChannelError` (below) at the adapter boundary; no `ZaloApiException`/HTTP exception escapes.
- All JSON (Meta payloads, persisted raw events) uses source-generated `JsonSerializerContext` — Native AOT, trimming-safe.
- Capability flags drive UI: the composer hides features a channel cannot do instead of failing at send time.

## Contract sketch

```csharp
namespace Nx.Abstractions.Omnichannel;

public enum ChannelKind : byte { ZaloPersonal = 1, FacebookMessenger = 2 /* ZaloOa = 3 (later) */ }

[Flags]
public enum ChannelCapabilities
{
    None = 0, Text = 1, Image = 2, Video = 4, File = 8, Audio = 16,
    Reply = 32,            // quote/reply to a provider message
    Recall = 64,           // unsend outbound message; no channel implements it in v1 (agent recall retired in 202)
    Reaction = 128,
    Typing = 256,
    ReadReceiptOut = 512,  // we can mark customer messages seen
    DeliveryStatusIn = 1024, ReadStatusIn = 2048,
    MessagingWindow = 4096 // outbound restricted by a provider window (Messenger)
}

public interface IChannelAdapter
{
    ChannelKind Kind { get; }
    ChannelCapabilities Capabilities { get; }

    // Connect / login
    ValueTask<ConnectStart> BeginConnectAsync(OrganizationId organization, ConnectRequest request, CancellationToken ct);
    ValueTask<ConnectProgress> PollConnectAsync(OrganizationId organization, ConnectHandle handle, CancellationToken ct);
    ValueTask StartAsync(ChannelAccount account, IInboundSink sink, CancellationToken ct);   // begin receiving
    ValueTask StopAsync(ChannelAccountId account, CancellationToken ct);

    // Inbound normalization (webhook-staged channels; realtime channels call the sink directly)
    IReadOnlyList<InboundEvent> Normalize(ChannelAccount account, ReadOnlySpan<byte> rawEvent);

    // Outbound
    ValueTask<SendResult> SendAsync(ChannelAccount account, OutboundMessage message, CancellationToken ct);
    ValueTask RecallAsync(ChannelAccount account, ProviderMessageRef target, CancellationToken ct); // reserved; unused in v1
    ValueTask MarkSeenAsync(ChannelAccount account, ProviderThreadRef thread, ProviderMessageRef upTo, CancellationToken ct);
    ValueTask SendTypingAsync(ChannelAccount account, ProviderThreadRef thread, CancellationToken ct);

    // Media + profile
    ValueTask<StoredMedia> FetchInboundMediaAsync(ChannelAccount account, ProviderMedia media, CancellationToken ct);
    ValueTask<ProviderProfile?> GetProfileAsync(ChannelAccount account, ProviderUserRef user, CancellationToken ct);

    // Gap recovery after downtime / re-login
    ValueTask BackfillAsync(ChannelAccount account, DateTimeOffset since, IInboundSink sink, CancellationToken ct);
}

public interface IInboundSink { ValueTask AcceptAsync(InboundEvent evt, CancellationToken ct); }
```

## Normalized records

| Record | Required fields | Notes |
| :--- | :--- | :--- |
| `InboundEvent` (union) | `ChannelAccountId`, `ProviderEventKey`, `OccurredAt` | Variants: `InboundMessage`, `OutboundEcho`, `DeliveryUpdate`, `ReadUpdate`, `RecallNotice`, `ReactionNotice`, `AccountStatusChanged`. |
| `InboundMessage` | `ProviderThreadRef`, `ProviderUserRef`, `ProviderMessageId`, `Text?`, `IReadOnlyList<ProviderMedia>`, `ReplyTo?`, `SenderDisplayName?` | `ProviderMessageId` is the dedupe key. Text is stored as received (NFC-normalize for search; keep original). |
| `OutboundEcho` | same + `ProviderClientMessageId?` | A message sent by the business outside Nx (Zalo phone app with `IsSelf`, Messenger `is_echo` from Page Inbox) — record, never re-send. Match to our own pending send by client id first. |
| `DeliveryUpdate` / `ReadUpdate` | `ProviderThreadRef`, `Watermark` (timestamp) or message ids | Apply as "all outbound ≤ watermark are delivered/read". Monotonic: never move backwards. |
| `ProviderMedia` | `Kind`, `ProviderUrl`, `FileName?`, `MimeType?`, `SizeHint?` | URL is short-lived; fetch promptly (see media rules). |
| `OutboundMessage` | `ConversationId`, `ClientMessageId` (Nx-generated, idempotency), `Text?`, `MediaRefs`, `ReplyTo?`, `MessagingTag?` | Has **no** note variant. `MessagingTag` only meaningful for Messenger (`HUMAN_AGENT`). |
| `SendResult` | `ProviderMessageId`, `ProviderClientMessageId?`, `AcceptedAt` | Persist provider id on the outbound row so echoes/receipts correlate. |
| `ChannelError` | `Code` (enum), `Retryable`, `RequiresRelogin`, `SafeMessage` | `SafeMessage` is shown to agents; raw provider text goes to diagnostics only (may contain tokens/proxy URIs). |

`ChannelError.Code` minimum set: `WindowClosed`, `RecipientUnavailable` (blocked/deleted), `RateLimited`, `AuthExpired`, `PermissionRevoked`, `MediaTooLarge`, `UnsupportedContent`, `ProviderUnavailable`, `PolicyViolation`, `Unknown`.

## Outbound send rules

- Outbound is a durable job: `Nx.Host` persists the outbound row (`status = queued`, `client_message_id` unique) in the PostgreSQL outbox table + `NOTIFY` **before** any provider call; the satellite worker (`satellites/Nx.Connector.Zalo` or `satellites/Nx.Connector.Messenger`, using `LISTEN/NOTIFY` + periodic sweep) claims and sends, stores `provider_message_id`, and updates status to `sent` or `failed(code)`. Retries reuse the same `client_message_id`; on ambiguous failure (timeout) query/echo-match before resending to avoid duplicates to the customer.
- Per-account outbound concurrency = 1 for Zalo personal (ordering + ban risk); per-account rate limit configurable (TBD defaults). Messenger: respect Graph rate-limit headers, back off on error codes for throttling.
- Status machine: `queued → sending → sent → delivered → read`, or `→ failed`. A message becomes recalled only through the customer's own recall event (inbound), never by an agent action in v1.
- Validate media against per-channel limits before upload; transcode is out of scope v1 (reject with `MediaTooLarge`/`UnsupportedContent`).

## Media rules

- Inbound: pipeline stores the message immediately with media `pending`, a media worker calls `FetchInboundMediaAsync`, streams to the organization's private bucket (key prefix `organization/{organizationId}/omni/…`), records hash/size/mime, flips to `ready`. Failed fetch after retries → `unavailable` placeholder (never keep provider URL as the canonical link).
- Outbound: agents upload via the `satellites/Nx.Sidecar` presign flow; the satellite adapter reads the object from S3 and pushes bytes to the provider.
- Run a content-type sniff (magic bytes), not just the provider-declared mime. TBD: AV scanning for self-host.
