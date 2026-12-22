# Packets & opcodes

Verified against Nalix `samples/*/Contracts/*.cs`, `src/Nalix.Codec/DataFrames/PacketRegistry.cs`,
`src/Nalix.Abstractions/Serialization/*`, `analyzers/.../SerializationMember.cs`, and Nalix's
`wire-and-crypto` skill.

## Packet shape (copy exactly)

```csharp
namespace Nx.Contracts.Chat;

[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendMessageRequest : PacketBase<SendMessageRequest>, IPacketStaticOpcode
{
    public static ushort StaticOpCode => ChatOpCode.SendMessageRequest;

    [SerializeOrder(0)] public ulong ConversationId { get; set; }
    [SerializeOrder(1)] public Guid ClientMessageId { get; set; }   // idempotency key (chat-domain skill)
    [SerializeOrder(2)] public string Text { get; set; } = string.Empty;

    [SerializeIgnore] public bool LocalOnly { get; set; }
}
```

- `partial`, `sealed`, public parameterless ctor, inherits `PacketBase<TSelf>`. No hand-written `Length` /
  `ResetForPool()`; if you must override `ResetForPool()`, call `base.ResetForPool()` and reset every field (`NALIX107`).
- Every wire member has an explicit, unique `[SerializeOrder(n)]`. **Unattributed public/internal members are
  serialized** (sort key `int.MaxValue`) — mark every non-wire member `[SerializeIgnore]`. Duplicate keys (`NALIX014`)
  are a bug: tie-break by declaration order means a cosmetic reorder swaps wire bytes.
- `[SerializeOrder]` is a sort key and must stay unique and contiguous from 0 (guard test); renumber when removing a field.
- `IFixedSizeSerializable` only when every member is fixed-width. `IPacketValidatable` for server-side shape checks
  (lengths, enum ranges) — the dispatcher calls `Validate` before middleware and the handler, so do not re-call it in the handler; Nalix's `[Length]`/`[ValueRange]`
  validation attributes exist in `Nalix.Abstractions.Validation` (verify enforcement path before relying on them).
- Nalix has no per-field array bound. Cap list sizes with `IPacketValidatable.Validate` on the packet (the dispatcher runs it
  before middleware and the handler; it answers `MALFORMED_PACKET` and increments the connection error count); keep the
  service-level check as defense in depth. Example: `SetOrganizationUnitMembers.MaxMemberIds`.
- Every C2S `string` / `T[]` property needs a `public const int Max<Property>` and a `Validate` using
  `Nx.Contracts.Common.Wire.WireBounds`; `C2SBoundsTests` and `c2s-bounds.v1.txt` fail a new packet without them. Clients use the
  same constants (service limit = wire bound minus `WireBounds.TextSlack` for trimmed text) so a legitimate user never triggers `MALFORMED_PACKET`.
- Strings and arrays cap at `SerializerBounds.MaxString`/`MaxArray` (1 MiB). Enforce Nx limits far below that
  (message text, list sizes) in `Validate` — never trust the codec cap as a product limit.
- Types: prefer `ulong` (Snowflake) / `Guid` IDs, `long` Unix-ms timestamps, enums with explicit underlying type
  and explicit values (e.g., `OpStatus : byte`, `ClientPlatform`). No `DateTime` (kind/offset ambiguity), no
  `decimal` across platforms without a test.

## Standard write status (`OpStatus` + `MutationResult`)

- `OpStatus : byte` in `Nx.Contracts.Common` is the standard domain/operation status enum.
- `MutationResult` (`SharedOpCode.MutationResult = 0x7F00` in `Nx.Contracts.Common`) carries `OpStatus Status`
  and `ushort RequestOpCode` for standard write/mutation acknowledgements that need no extra payload;
  specialized responses carry `OpStatus Status` alongside their domain fields.

## Nullable pitfalls

- `T?` on a value type writes a 1-byte presence flag + payload. Legal, but `T` ↔ `T?` is a wire change.
- Use nullable only when "absent" must differ from a valid zero (`0`, `Guid.Empty`). Otherwise use a sentinel.
- Reference types (`string`, arrays) have their own null marker; decide per field whether null is meaningful and
  normalise (`string.Empty`) in the adapter so domain code never sees wire nulls by accident.
- Nested complex types: keep them `[SerializePackable]` structs/classes in `Nx.Contracts.*`, same rules recursively.

## Wire evolution — development-phase rule

The codec is positional with no field tags and **rejects** a body that is short or has trailing bytes
(`PacketRegistry.Deserialize` → `SerializationFailureException`), so both sides always change together.

Until the first public release, packets, fields, opcodes and names may be added, removed, renamed or renumbered freely. The same PR must update the handlers, every client sender/subscriber, the tests, `wire-manifest.v1.txt` (edited by hand, sorted by opcode) and the docs. `WireProtocol.Version` stays `1` during development. `WireHello`, `WireHelloReply` and `MutationResult` stay frozen so version negotiation and generic acknowledgements always decode. A retired opcode value is left as a comment in its `*OpCode` class and is not reused within the same development cycle. At the first public release the strict regime returns: shipped shapes are frozen, additive-only, `WireProtocol.Version` bumps on any breaking change.

- Golden manifest: a test in `Nx.Contracts.Tests` emits `opcode, type, [order:name:type]*` for every packet and
  diffs against `wire-manifest.v1.txt`. Edit the affected line by hand (there is no update switch) and review the
  diff together with the handlers, clients and tests that changed with it.
- Naming: S2C packets end in `Reply` (direct response) or `Event` (unsolicited push); C2S packets never do
  (`WireNamingConventionTests`). Verbs: `Sync*` = reconcile read after connect (snapshot or delta), `List*` =
  on-demand list, `Get*` = single item.

## Opcode allocation

- Single source of truth: per-module `*OpCode` static classes (`public const ushort`) in each `Nx.Contracts.*` project:
  - `0x0000–0x00FF`: Nalix framework reserved (`NALIX035`)
  - `0x1000–0x13FF`: `IdentityOpCode` (`Nx.Contracts.Identity`)
  - `0x2000–0x2FFF`: `ChatOpCode` (`Nx.Contracts.Chat`)
  - `0x4000–0x4FFF`: `OmnichannelOpCode` (`Nx.Contracts.Omnichannel`)
  - `0x6000–0x63FF`: `StorageOpCode` (`Nx.Contracts.Storage`)
  - `0x7F00–0x7FFF`: `SharedOpCode` (`Nx.Contracts.Common`: `MutationResult = 0x7F00`, `WireHello = 0x7F01`, `WireHelloReply = 0x7F02`)
- A unit test in `Nx.Contracts.Tests` asserts: every const lies in its module's band; no duplicates; no value in
  `0x0000–0x00FF`; every packet's `StaticOpCode` maps to a const.
- Within a band:
  - Requests at even offsets, their direct response at `request + 1` (`0x2000` request → `0x2001` response); a documented shared reply (`OpenRoomReply`, `SendChannelMessageReply`) may answer several requests.
  - Server→client events (unsolicited pushes) in the band's upper half (Chat: `0x2800–0x2FFF`).
  - Streams: request at even offset, the stream item type at `+1`.
- Retired opcode values stay as comments in their `*OpCode` class and are not reused within the same development cycle (see the development-phase rule above).
- Nalix analyzers catch duplicate `StaticOpCode` (`NALIX068`/`NALIX106`) and reserved-range use (`NALIX035`) within a
  compilation; the band test covers cross-assembly uniqueness and module ownership. Make sure each `Nx.Contracts.*`
  project references `Nalix.Analyzers` so these diagnostics actually run.

## Streams (lists, history pages, search results)

- Prefer returning `IAsyncEnumerable<TItem>` from the handler: the runtime sends every item via `ReplyAsync`
  (`PacketDispatchOptions.Execution.cs`). Verify in that file how completion is signalled for your Nalix version
  before relying on "no terminator packet needed"; if items implement `IPacketStreamable`/`IPacketStreamTerminator`,
  always send an explicit terminator — including for zero items — so the client never waits for a timeout.
- A refusal (no access) is a status-bearing terminator, never an empty list.
- Page size bounded server-side; stream for > ~50 items, single response packet for small fixed lists.

## Pooling (packets)

- Server: `using PacketScope<T> lease = PacketFactory<T>.Acquire();` around an awaited send, or
  `context.Sender.ReplyAsync(lease.Value).DisposeOnCompletionAsync(lease)` with `try { … } catch { lease.Dispose(); throw; }`.
- Never keep a packet reference after its scope is disposed; it may already be re-rented.
- `BufferLease` payload fields are for gateways/relays only; Nx chat packets use ordinary strings/arrays.
