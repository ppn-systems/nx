# Packets & opcodes

Verified against `samples/*/Contracts/*.cs`, `src/Nalix.Codec/DataFrames/PacketRegistry.cs`,
`src/Nalix.Abstractions/Serialization/*`, `analyzers/.../SerializationMember.cs`, and Nalix's
`wire-and-crypto` skill.

## Packet shape (copy exactly)

```csharp
namespace Nx.Protocol.Chat;

[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendMessageRequest : PacketBase<SendMessageRequest>, IPacketStaticOpcode
{
    public static ushort StaticOpCode => NxOpCodes.Chat.SendMessageRequest;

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
- `[SerializeOrder]` is a sort key, not a slot: gaps cost nothing; never renumber to close them.
- `IFixedSizeSerializable` only when every member is fixed-width. `IPacketValidatable` for server-side shape checks
  (lengths, enum ranges) — call it in the handler before any domain work; Nalix's `[Length]`/`[ValueRange]`
  validation attributes exist in `Nalix.Abstractions.Validation` (verify enforcement path before relying on them).
- Strings and arrays cap at `SerializerBounds.MaxString`/`MaxArray` (1 MiB). Enforce Nx limits far below that
  (message text, list sizes) in `Validate` — never trust the codec cap as a product limit.
- Types: prefer `ulong` (Snowflake) / `Guid` IDs, `long` Unix-ms timestamps, enums with explicit underlying type
  and explicit values. No `DateTime` (kind/offset ambiguity), no `decimal` across platforms without a test.

## Nullable pitfalls

- `T?` on a value type writes a 1-byte presence flag + payload. Legal, but `T` ↔ `T?` is a wire change.
- Use nullable only when "absent" must differ from a valid zero (`0`, `Guid.Empty`). Otherwise use a sentinel.
- Reference types (`string`, arrays) have their own null marker; decide per field whether null is meaningful and
  normalise (`string.Empty`) in the adapter so domain code never sees wire nulls by accident.
- Nested complex types: keep them `[SerializePackable]` structs/classes in `Nx.Protocol`, same rules recursively.

## Wire evolution — what is and is not compatible

The codec is positional with no field tags and **rejects** a body that is short or has trailing bytes
(`PacketRegistry.Deserialize` → `SerializationFailureException`). Therefore:

| Change | Before the packet ships in a released `NxProtocolVersion` | After it ships |
| :--- | :--- | :--- |
| Append field (highest order key) | Allowed | **Breaking** — new packet + opcode |
| Reorder / renumber relative order | Allowed with care | Forbidden |
| Change a field type (incl. `T`↔`T?`) | Allowed | Forbidden |
| Remove field | Allowed | Forbidden — stop populating, keep declaration |
| Reuse an opcode | Forbidden | Forbidden — retired opcodes stay retired |

- Evolution path for a shipped packet: define `SendMessageRequestV2` with a new opcode in the same band, mark it
  `[NxSince(version)]`, keep the old handler while the old version is inside the supported range, and mark the old
  type `[NxUntil(version)]`. The gate and the publisher use these to choose per connection (see `protocol-version.md`).
- TBD: whether to give high-churn packets a trailing `byte[] Ext` extension blob (versioned sub-encoding) to reduce
  opcode churn. Default: no — new opcode is simpler to reason about.
- Golden manifest: a test emits `opcode, type, [order:name:type]*` for every packet and diffs against a checked-in file.
  Any diff in a shipped packet fails CI. Review the manifest diff, not the C#.

## Opcode allocation

- Single source of truth: `Nx.Protocol.NxOpCodes` with nested static classes per module (`System`, `Auth`, `Chat`,
  `Presence`, `Omnichannel`, `Admin`, `Files`, `Notify`), all `public const ushort`.
- Band table is in `SKILL.md`. A unit test asserts: every const lies in its module's band; no duplicates; no value in
  `0x0000–0x00FF`; dev band `0xF000–0xFEFF` absent from release builds; every packet's `StaticOpCode` maps to a const.
- Within a band:
  - Requests at even offsets, their direct response at `request + 1` (`0x2000` request → `0x2001` response).
  - Server→client events (unsolicited pushes) in the band's upper half (Chat: `0x2800–0x2FFF`).
  - Streams: request at even offset, the stream item type at `+1`.
- Never reorder or "compact" a band. Retired opcodes are listed as comments with the version that retired them.
- Nalix analyzers catch duplicate `StaticOpCode` (`NALIX068`/`NALIX106`) and reserved-range use (`NALIX035`) within a
  compilation; the band test covers what the analyzer cannot (module ownership, release/dev split). Make sure
  `Nx.Protocol` references `Nalix.Analyzers` so these diagnostics actually run.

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
