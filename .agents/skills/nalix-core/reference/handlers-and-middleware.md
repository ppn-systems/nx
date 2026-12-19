# Handlers, middleware, replies, fan-out, seam

Verified against Nalix `src/Nalix.Runtime/Middleware/*`, `Dispatching/Options/PacketDispatchOptions.*`,
`Extensions/ConnectionUserExtensions.cs`, `Groups/*`, `src/Nalix.Abstractions/Networking/*`,
`samples/*/Server/*Handlers.cs`.

## Seam types (Nx-owned; names are the rule, shapes indicative)

| Nx type | Lives in | Role |
| :--- | :--- | :--- |
| `NxRequestContext` (readonly record struct) | `Nx.Application` / `Nx.Abstractions` | `OrganizationId`, `UserId`, `DeviceId`, `ConnectionKey` (ulong), `Roles`, `CancellationToken`. Built by `Nx.Handlers` from the connection. |
| `IRealtimePublisher` | `Nx.Abstractions` | `ToUserAsync`, `ToConversationAsync`, `ToOrganizationAsync`, `ToConnectionAsync`, join/leave group. Implemented in `Nx.Handlers`. **Backplane seam.** |
| `INxConnectionRegistry` | `Nx.Handlers` | Per-`ConnectionId` Nx state (`WireHello` accepted, principal, organization). Cleared on `IConnectionHub.ConnectionUnregistered`. |
| `OpStatus` (`byte` enum) & `MutationResult` | `Nx.Contracts.Common` | Standard domain/write outcome code (`Status`, `RequestOpCode`). |
| `NxResult<T>` | `Nx.Socket` | Merges `OpStatus`, Nalix `Directive` FAIL, timeout, disconnect into one result for ViewModels. |

Domain/application services (`Nx.Domain`, `Nx.Application`) take `NxRequestContext` + plain command records and
return result records. They never touch `IConnection`, `IPacketContext<T>`, packets, `PermissionLevel`, or
`InstanceManager`.

## Handler pattern (`Nx.Handlers`)

```csharp
[PacketHandler("Nx.Chat.Messages")]
public static partial class ChatMessageHandlers
{
    [Inject] private static IChatCommands s_chat = null!;          // domain service, registered by composition root
    [Inject] private static INxConnectionRegistry s_connections = null!;

    [PacketOpcode(ChatOpCode.SendMessageRequest)]
    [PacketPermission(PermissionLevel.USER)]
    [PacketEncryption(true)]
    [PacketTimeout(5_000)]
    [PacketRateLimit(20, burst: 2.0, PolicyId = "chat.send")]
    [NxRequire(NxPermission.ChatPost)]                               // read by OrganizationScopeMiddleware
    public static async ValueTask HandleSendAsync(IPacketContext<SendMessageRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        NxRequestContext rc = s_connections.ToRequestContext(context.Connection, context.CancellationToken);
        SendMessageRequest req = context.Packet;
        SendMessageCommand cmd = new(req.ConversationId, req.ClientMessageId, req.Text);   // copy out first

        SendMessageResult result = await s_chat.SendAsync(rc, cmd).ConfigureAwait(false);

        using PacketScope<SendMessageResponse> lease = PacketFactory<SendMessageResponse>.Acquire();
        SendMessageResponse res = lease.Value;
        res.Status = result.Status;          // OpStatus.Ok / NotMember / Duplicate / TooLong ...
        res.MessageId = result.MessageId;
        res.Seq = result.Seq;
        await context.Sender.ReplyAsync(res).ConfigureAwait(false);
    }
}
```

Rules:
- `[PacketHandler("Nx.<Module>.<Area>")]` on every controller (generator emits the dispatch table; missing it throws
  at registration). One controller per area; register each explicitly with `MapHandlers` in `Nx.Host`.
- `[Inject]` fields resolve from `InstanceManager` only when the dispatcher activates the controller. Static
  controllers use `private static` fields. `Nx.Host` (the composition root) registers Nx services into
  `InstanceManager` once at startup; nothing else in Nx calls `InstanceManager`.
- Expected failures → `OpStatus` in `MutationResult` or the typed response. Unexpected exceptions → caught by
  `HandlerFaultMiddleware` (`110`), which logs with correlation ID and replies with a fault `OpStatus`; never let
  a request go unanswered.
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
| Push to a conversation/channel | `hub.MulticastAsync(groups, "o:{organization}/c:{id}", packet)` / `MulticastExceptAsync` |
| Everyone on the node | `BroadcastAsync` — **not used** by Nx (crosses organizations) |

- `hub` = `IConnectionBroadcaster`, `groups` = `IConnectionGroupRegistry` (registered by `UseGroups()`); both are
  touched only inside the `IRealtimePublisher` implementation in `Nx.Handlers`.
- Fan-out serializes once and encrypts per connection. Since `WireProtocol.Version` uses strict `==` equality, all
  connected clients on a node speak the same wire version.
- Group naming: user → Nalix's `MapToUserAsync(userId, connection)` (prefix `__user_:`; Nx user IDs are globally unique);
  organization → `o:{organizationId}`; conversation → `o:{organizationId}/c:{conversationId}`; omnichannel queues → `o:{organizationId}/q:{queueId}`.
- Join groups only after `WireHello` + auth succeed, from the domain's membership truth (DB). Rejoin after every
  reconnect (resume does not restore Nx groups). `GroupMembershipObserver` removes a closed connection from all groups.
- Membership change (kicked from channel, account disabled) → leave group on every live connection of that user
  immediately, then push the event; disabled account → `Disconnect(reason)` all its connections.

## Middleware

Contract: `IPacketMiddleware<IPacket>.InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)`,
class attributes `[MiddlewareOrder(n)]` and `[MiddlewareStage(MiddlewareStage.Inbound|Outbound|Both) { AlwaysExecute = … }]`.
Inbound runs ascending, outbound descending; `AlwaysExecute` runs even if the handler throws. Not calling `next`
short-circuits. Register with `ConfigureDispatchOptions(o => o.WithMiddleware(instance))` in `Nx.Host`.

| Order | Middleware | Owner | Must do | Must not do |
| :--- | :--- | :--- | :--- | :--- |
| -50 | `PermissionMiddleware` | Nalix (fixed) | Coarse `PermissionLevel` gate, fail-closed. | — |
| 10 | `ProtocolGateMiddleware` | `Nx.Handlers` | Allow Nalix `< 0x0100`, `WireHello` (`0x7F01`), and connections with `WireHello` accepted on **this** `ConnectionId`; disconnect otherwise. | Read the DB; trust connection attributes (copied on resume). |
| 50 | `RateLimitMiddleware` | Nalix (standard) | Per-connection token buckets (`Partition = Connection`) from `[PacketRateLimit]` plus a per-connection global bucket (`NX_RATE_LIMIT_CAPACITY` 64 / `NX_RATE_LIMIT_REFILL_PER_SECOND` 32) and a soft per-IP aggregate (`NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` 100). | — |
| 75 | `TimeoutMiddleware` | Nalix (fixed) | Enforce `[PacketTimeout]`. | — |
| 100 | `OrganizationScopeMiddleware` | `Nx.Handlers` | Resolve principal/organization from registry; evaluate `[NxRequire]` against role/capabilities; reject unauthenticated/forbidden targets with `MutationResult`. | DB round-trips per packet. |
| 110 | `HandlerFaultMiddleware` | `Nx.Handlers` | Catch unhandled middleware exceptions, log with correlation ID, and reply with `OpStatus.Fault`. Note: in Nalix 14.4.3, terminal `AwaitHandlerAndRespondAsync` catches handler exceptions internally, invokes `WithErrorHandling`, and emits a `Control` `FAIL` directive. | Swallow `OperationCanceledException` silently without tracking; log secrets or message bodies. |

- Order rationale: `PermissionMiddleware` (`-50`) gates coarse level first; `ProtocolGateMiddleware` (`10`) blocks
  pre-`WireHello` app traffic; Nalix `RateLimitMiddleware` (standard, `50`) and `TimeoutMiddleware` (`75`) apply Nalix's fixed
  transport policies; `OrganizationScopeMiddleware` (`100`) enforces tenant isolation and fine-grained permissions right before
  dispatch; `HandlerFaultMiddleware` (`110`) wraps handler execution directly.
- Read handler metadata via `context.Attributes.Permission/RateLimit/Timeout` and Nx custom attributes via
  `context.Attributes.GetCustomAttribute<NxRequireAttribute>()` — the handler generator emits custom attributes into
  metadata, so no reflection at runtime.
- Nx attribute classes must have constructor arguments of constant/enum types only (the generator re-renders them).
- Denials: Nalix middlewares send a `Directive` (FAIL + `ProtocolReason`, throttled by `DirectiveGuard`) and increment
  the connection's error count. Nx middlewares/fault handlers reply with `OpStatus` (e.g. via `MutationResult`) when
  appropriate or disconnect on protocol violations (`ProtocolGateMiddleware`).

## Coarse permission levels (Nalix `PermissionLevel`, `MinimumLevel` evaluation)

| Level | Nx meaning |
| :--- | :--- |
| `NONE` | Pre-handshake. Nalix system handlers only. |
| `ESTABLISHED` | Handshake done (set by `HandshakeHandlers`). `WireHello` (`0x7F01`) and sign-in (`IdentityOpCode`) packets. |
| `USER` | Authenticated organization member (set after sign-in succeeds, post-`WireHello`). Default for app handlers. |
| `SUPERVISOR` | Omnichannel supervisor / oversee auditor (if mapped to a level, or handled via `[NxRequire]` roles). |
| `TENANT_ADMINISTRATOR` | Organization admin. |
| `SYSTEM_ADMINISTRATOR` | SaaS operator tooling only; never grants access to organization message content. |

Fine-grained rights (channel owner, omnichannel agent, oversee reader) are Nx roles checked by `[NxRequire]` + domain,
not new levels. Set `connection.Level`/`UserId` only in `Nx.Handlers` after successful authentication.

## Lifetime & pooling checklist

- `IPacketContext<T>`: Pooled → InUse → Returned at handler return. Extract values first; `IConnection` itself is not
  pooled but do not hold it beyond the registry's lifetime (`ConnectionUnregistered`).
- Response/push packets: rented and disposed; broadcast packets disposed after the multicast `Task` completes.
- No per-message `new` of packets on hot paths; `PacketFactory<T>.Acquire()` / `PacketBase<T>.Create()`.
- `Nalix.Analyzers` lease/pool diagnostics (`NALIX039`, `NALIX107–110`, `NALIX116`, `NALIX119–121`) are errors in Nx
  projects.
