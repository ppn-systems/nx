# Wire, protocol, and privacy tests

## Opcode uniqueness

- What the Nalix analyzers cover (verified in the Nalix analyzer catalog):
  - `NALIX001`: duplicate opcode within one controller.
  - `NALIX068`: duplicate `StaticOpCode` among `[Packet]` types in the same compilation.
  - `NALIX035`: use of the reserved range `0x0000–0x00FF`.
  - `NALIX014`: duplicate `[SerializeOrder]`.
- What they do **not** cover: duplicates across assemblies, or across controllers in different projects.
  Nx therefore needs a test in `Nx.Contracts.Tests` that collects every opcode (packet `StaticOpCode` + handler `[PacketOpcode]`) from all Nx assemblies and asserts that they are unique and fall inside their allocated band.
- Opcode bands live in per-module `*OpCode` static classes in each `Nx.Contracts.*` project:
  - `0x0000–0x00FF`: Nalix framework reserved (`NALIX035`)
  - `0x1000–0x13FF`: `IdentityOpCode` (`Nx.Contracts.Identity`)
  - `0x2000–0x2FFF`: `ChatOpCode` (`Nx.Contracts.Chat`)
  - `0x4000–0x4FFF`: `OmnichannelOpCode` (`Nx.Contracts.Omnichannel`)
  - `0x6000–0x63FF`: `StorageOpCode` (`Nx.Contracts.Storage`)
  - `0x7F00–0x7FFF`: `SharedOpCode` (`Nx.Contracts.Common`: `MutationResult=0x7F00`, `WireHello=0x7F01`, `WireHelloReply=0x7F02`)
- Opcodes are never reused, even after a packet is deleted. A deleted opcode stays in a `RetiredOpcodes` list that the test checks.

## Wire golden file

- A test serializes a canonical instance of every packet and compares it with a committed golden manifest (opcode, type name, ordered field list with types, plus a hex sample).
- Additive change (new field with a higher `SerializeOrder`) → regenerate the golden file deliberately (an env var like `NX_UPDATE_GOLDEN=1`). The diff must show **appends only**.
- Any reorder, type change, removal, or opcode change → the golden diff shows a non-append. This counts as a breaking change, so follow `review-gates` protocol-version rules.
- Remember the Nalix rule: an unattributed public/internal member serializes at `int.MaxValue`. Non-wire members must be `[SerializeIgnore]`, and the golden test catches the slip.

## Protocol compatibility

- `WireProtocol.Version` (`public const ushort Version = 1;` in `Nx.Contracts.Common`) is compared strictly for **exact equality (`==`)** in `C2S/WireHello` (`ProtocolVersion`, `ClientPlatform`, `Build`) → `S2C/WireHelloReply` (`WireHelloStatus`, `RequiredVersion`), never `>=` or `min..max` ranges.
- Handshake tests: matching `WireProtocol.Version` succeeds; mismatch returns `WireHelloReply` with `VersionMismatch` and `RequiredVersion` and disconnects; repeat `WireHello` returns `WireHelloStatus.AlreadyNegotiated`; `ProtocolGateMiddleware` (order 10) allows only Nalix `<0x0100`, `WireHello`, and negotiated connections, disconnecting otherwise.
- `Nx.Socket.Tests` tests server→client packets and `WireHello` handshake handling. (The chat client has no Browser/WASM head; the admin portal under `wasm/` is Blazor WebAssembly. No TS SDK exists.)

## Push payload privacy

- Every push builder (FCM data message, APNs payload, desktop notification) is tested with a message whose text contains a sentinel string (e.g. `"SENTINEL-7f3a"`) and an attachment whose name is a sentinel.
- Serialize the final provider payload (the JSON/dict actually sent) and assert that neither sentinel appears anywhere in it. Also check the sender's display name if the policy forbids it. TBD: whether the sender name/channel name is allowed in push.
- The same sentinel technique applies to log output: capture logs with a test logger provider during a send/receive flow and assert that the sentinel is absent.

## Vietnamese search

- Fixtures must include NFC and NFD forms of the same word, `đ/Đ`, tone marks on `ư/ơ`, and mixed case.
- Assert that the query `"nguyen van a"` matches `"Nguyễn Văn A"` and that an exact-diacritic query ranks the exact match first, if ranking is implemented.
- Run these against real PG with the `unaccent` extension (integration), never against an in-memory imitation.
