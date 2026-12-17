# Handlers, middleware, replies, fan-out, seam

Verified against `src/Nalix.Runtime/Middleware/*`, `Dispatching/Options/PacketDispatchOptions.*`,
`Extensions/ConnectionUserExtensions.cs`, `Groups/*`, `src/Nalix.Abstractions/Networking/*`,
`samples/*/Server/*Handlers.cs`.

## Seam types (Nx-owned; names are the rule, shapes indicative)

| Nx type | Lives in | Role |
| :--- | :--- | :--- |
| `NxRequestContext` (readonly record struct) | application layer | `OrgId`, `UserId`, `DeviceId`, `ConnectionKey` (ulong), `ProtocolVersion`, `Roles`, `CancellationToken`. Built by the adapter from the connection. |
| `IRealtimePublisher` | application layer (interface) | `ToUserAsync`, `ToConversationAsync`, `ToOrgAsync`, `ToConnectionAsync`, join/leave group. Implemented by `NalixRealtimePublisher`. **Backplane seam.** |
| `INxConnectionRegistry` | adapter | Per-`ConnectionId` Nx state (hello accepted, negotiated version, principal, org). Cleared on `IConnectionHub.ConnectionUnregistered`. |
| `NxStatus` (ushort enum) | `Nx.Protocol` | Domain outcome code on every response packet. |
| `NxResult<T>` | client SDK | Merges `NxStatus`, Nalix `Directive` FAIL, timeout, disconnect into one result for ViewModels. |

Domain services take `NxRequestContext` + plain command records and return result records. They never touch
`IConnection`, `IPacketContext<T>`, packets, `PermissionLevel`, or `InstanceManager`.

## Handler pattern (adapter)

```csharp
[PacketHandler("Nx.Chat.Messages")]
public static partial class ChatMessageHandlers
{
    [Inject] private static IChatCommands s_chat = null!;          // domain service, registered by composition root
    [Inject] private static INxConnectionRegistry s_connections = null!;

    [PacketOpcode(NxOpCodes.Chat.SendMessageRequest)]
    [PacketPermission(PermissionLevel.USER)]
    [PacketEncryption(true)]
    [PacketTimeout(5_000)]
    [PacketRateLimit(20, burst: 2.0, PolicyId = "chat.send")]
    [NxRequire(NxPermission.ChatPost)]                               // read by NxOrgScopeMiddleware
    public static async ValueTask HandleSendAsync(IPacketContext<SendMessageRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        NxRequestContext rc = s_connections.ToRequestContext(context.Connection, context.CancellationToken);
        SendMessageRequest req = context.Packet;
        SendMessageCommand cmd = new(req.ConversationId, req.ClientMessageId, req.Text);   // copy out first

        SendMessageResult result = await s_chat.SendAsync(rc, cmd).ConfigureAwait(false);

        using PacketScope<SendMessageResponse> lease = PacketFactory<SendMessageResponse>.Acquire();
        SendMessageResponse res = lease.Value;
        res.Status = result.Status;          // NxStatus.Ok / NotMember / Duplicate / TooLong ...
        res.MessageId = result.MessageId;
        res.Seq = result.Seq;
        await context.Sender.ReplyAsync(res).ConfigureAwait(false);
    }
}
```

Rules:
- `[PacketHandler("Nx.<Module>.<Area>")]` on every controller (generator emits the dispatch table; missing it throws
  at registration). One controller per area; register each explicitly with `MapHandlers`.
- `[Inject]` fields resolve from `InstanceManager` only when the dispatcher activates the controller. Static
  controllers use `private static` fields. The composition root registers Nx services into `InstanceManager` once at
  startup; nothing else in Nx calls `InstanceManager`. TBD: whether Nx uses MS.DI for the domain and bridges a
  fixed set of services into `InstanceManager`, or registers everything in `InstanceManager` directly.
- Expected failures → `Status` in the typed response. Unexpected exceptions → caught by an Nx wrapper that logs with
  correlation ID and replies `NxStatus.Internal`; never let a request go unanswered.
- Returning an `IPacket` from the handler auto-replies (runtime uses `ReplyAsync` when the packet's `SequenceId` is 0).
  Either return or call `ReplyAsync` — never both.
- Handler body does no I/O except through injected domain ports; no LINQ on hot paths; no capture of `context` in
  lambdas, tasks, or fields.
- Per-connection dispatch is strictly FIFO and non-concurrent. Keep handlers short; heavy work (search, export) uses
  `[PacketTimeout]` and bounded queries. If work must outlive the request, hand off copied values to a background
  queue and push the result later with `SendAsync` to that user.

## ReplyAsync vs SendAsync vs fan-out

| Situation | API |
| :--- | :--- |
| Response to a request / each stream frame | `context.Sender.ReplyAsync(packet)` (stamps request `SequenceId`) |
| Push to the same connection, unsolicited | `context.Sender.SendAsync(packet)` |
| Push to all devices of a user | `hub.SendToUserAsync(groups, userId, packet)` (`Nalix.Runtime.Extensions.ConnectionUserExtensions`) |
| Push to all devices of a user except the origin device | `hub.SendToUserExceptAsync(groups, userId, origin, packet)` |
| Push to a conversation/channel | `hub.MulticastAsync(groups, "o:{org}/c:{id}", packet)` / `MulticastExceptAsync` |
| Everyone on the node | `BroadcastAsync` — **not used** by Nx (crosses orgs) |

- `hub` = `IConnectionBroadcaster`, `groups` = `IConnectionGroupRegistry` (registered by `UseGroups()`); both are
  touched only inside `NalixRealtimePublisher`.
- Fan-out serializes once and encrypts per connection. Mixed protocol versions in one group need per-version buckets
  when the event packet differs by version (`protocol-version.md`).
- Group naming: user → Nalix's `MapToUserAsync(userId, connection)` (prefix `__user_:`; Nx user IDs are globally unique);
  org → `o:{orgId}`; conversation → `o:{orgId}/c:{conversationId}`; omnichannel queues → `o:{orgId}/q:{queueId}`.
- Join groups only after NxHello + auth succeed, from the domain's membership truth (DB). Rejoin after every
  reconnect (resume does not restore Nx groups). `GroupMembershipObserver` removes a closed connection from all groups.
- Membership change (kicked from channel, account disabled) → leave group on every live connection of that user
  immediately, then push the event; disabled account → `Disconnect(reason)` all its connections.

## Middleware

Contract: `IPacketMiddleware<IPacket>.InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)`,
class attributes `[MiddlewareOrder(n)]` and `[MiddlewareStage(MiddlewareStage.Inbound|Outbound|Both) { AlwaysExecute = … }]`.
Inbound runs ascending, outbound descending; `OutboundAlways` runs even if the handler throws. Not calling `next`
short-circuits. Register with `ConfigureDispatchOptions(o => o.WithMiddleware(instance))`.

| Order | Middleware | Must do | Must not do |
| :--- | :--- | :--- | :--- |
| -100 | `NxProtocolGateMiddleware` | Allow `NxHello` always; otherwise require registry entry for **this** `ConnectionId` with hello accepted; drop opcodes outside negotiated version (`[NxSince]`/`[NxUntil]` custom attributes); count violations and disconnect after N. | Read the DB; trust connection attributes (copied on resume). |
| -50 | `PermissionMiddleware` (Nalix) | Coarse level gate. | — |
| -40 | `NxOrgScopeMiddleware` | Resolve principal/org from registry; evaluate `[NxRequire]` against in-memory role cache; reject packet whose org field ≠ bound org. | DB round-trips per packet (cache roles; invalidate on change events). |
| 50 | `RateLimitMiddleware` (Nalix) | Per-IP buckets. Configure generously. | — |
| 60 | `NxUserRateLimitMiddleware` | Per-account + per-device buckets keyed by policy (send, typing, search, presign). | Reuse Nalix's per-IP limiter for per-user limits. |
| 75 | `TimeoutMiddleware` (Nalix) | Enforce `[PacketTimeout]`. | — |
| out/always | `NxAuditMetricsMiddleware` | Latency/outcome metrics per opcode; audit records for admin/oversee opcodes. | Log message content or tokens. |

- Order rationale: gate first (cheapest, blocks pre-hello noise); Nalix permission next (enum compare); org scope
  before limits so limits key on a resolved principal; timeout last so it wraps only the handler.
- Read handler metadata via `context.Attributes.Permission/RateLimit/Timeout` and Nx custom attributes via
  `context.Attributes.GetCustomAttribute<NxRequireAttribute>()` — the handler generator emits custom attributes into
  metadata, so no reflection at runtime.
- Nx attribute classes must have constructor arguments of constant/enum types only (the generator re-renders them).
- Denials: Nalix middlewares send a `Directive` (FAIL + `ProtocolReason`, throttled by `DirectiveGuard`) and increment
  the connection's error count. Nx middlewares do the same for policy denials and reply with `NxStatus` only when
  the response type is known (registry maps request opcode → response factory).

## Coarse permission levels (Nalix `PermissionLevel`, `MinimumLevel` evaluation)

| Level | Nx meaning |
| :--- | :--- |
| `NONE` | Pre-handshake. Nalix system handlers only. |
| `ESTABLISHED` | Handshake done (set by `HandshakeHandlers`). `NxHello` and sign-in packets. |
| `USER` | Authenticated org member (set after token validation in NxHello/sign-in). Default for app handlers. |
| `SUPERVISOR` | TBD: omnichannel supervisor / oversee auditor, or leave to `[NxRequire]` roles. |
| `TENANT_ADMINISTRATOR` | Org admin. |
| `SYSTEM_ADMINISTRATOR` | SaaS operator tooling only; never grants access to org message content. |

Fine-grained rights (channel owner, omnichannel agent, oversee reader) are Nx roles checked by `[NxRequire]` + domain,
not new levels. Set `connection.Level`/`UserId` only in the auth adapter after successful validation.

## Lifetime & pooling checklist

- `IPacketContext<T>`: Pooled → InUse → Returned at handler return. Extract values first; `IConnection` itself is not
  pooled but do not hold it beyond the registry's lifetime (`ConnectionUnregistered`).
- Response/push packets: rented and disposed; broadcast packets disposed after the multicast `Task` completes.
- No per-message `new` of packets on hot paths; `PacketFactory<T>.Acquire()` / `PacketBase<T>.Create()`.
- `Nalix.Analyzers` lease/pool diagnostics (`NALIX039`, `NALIX107–110`, `NALIX116`, `NALIX119–121`) are errors in Nx
  projects.
