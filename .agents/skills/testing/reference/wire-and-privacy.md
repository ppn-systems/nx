# Wire, protocol, and privacy tests

## Opcode uniqueness

- What the Nalix analyzers cover (verified in the Nalix analyzer catalog):
  - `NALIX001`: duplicate opcode within one controller.
  - `NALIX068`: duplicate `StaticOpCode` among `[Packet]` types in the same compilation.
  - `NALIX035`: use of the reserved range `0x0000–0x00FF`.
  - `NALIX014`: duplicate `[SerializeOrder]`.
- What they do **not** cover: duplicates across assemblies, or across controllers in different projects.
  Nx therefore needs a test in `Nx.Contracts.Tests` that collects every opcode (packet `StaticOpCode` + handler `[PacketOpcode]`) from all Nx assemblies and asserts that they are unique and fall inside their allocated band.
- Opcode bands are allocated per feature area (internal chat, presence, files, omnichannel, admin, …) in a single table in the protocol doc or ADR. TBD: the band table. The test reads the bands from one constant source.
- Opcodes are never reused, even after a packet is deleted. A deleted opcode stays in a `RetiredOpcodes` list that the test checks.

## Wire golden file

- A test serializes a canonical instance of every packet and compares it with a committed golden manifest (opcode, type name, ordered field list with types, plus a hex sample).
- Additive change (new field with a higher `SerializeOrder`) → regenerate the golden file deliberately (an env var like `NX_UPDATE_GOLDEN=1`). The diff must show **appends only**.
- Any reorder, type change, removal, or opcode change → the golden diff shows a non-append. This counts as a breaking change, so follow `review-gates` protocol-version rules.
- Remember the Nalix rule: an unattributed public/internal member serializes at `int.MaxValue`. Non-wire members must be `[SerializeIgnore]`, and the golden test catches the slip.

## Protocol compatibility

- A golden **N-1 corpus**: committed bytes produced by the previous released protocol version. The current server must decode them, or must reject them with the defined "client too old" error when the minimum version has been bumped.
- The client SDK test does the reverse for server→client packets. Add a TS SDK check if a web client consumes the TS SDK. TBD: does the Browser head use the C# SDK in WASM, or the TS SDK?

## Push payload privacy

- Every push builder (FCM data message, APNs payload, desktop notification) is tested with a message whose text contains a sentinel string (e.g. `"SENTINEL-7f3a"`) and an attachment whose name is a sentinel.
- Serialize the final provider payload (the JSON/dict actually sent) and assert that neither sentinel appears anywhere in it. Also check the sender's display name if the policy forbids it. TBD: whether the sender name/channel name is allowed in push.
- The same sentinel technique applies to log output: capture logs with a test logger provider during a send/receive flow and assert that the sentinel is absent.

## Vietnamese search

- Fixtures must include NFC and NFD forms of the same word, `đ/Đ`, tone marks on `ư/ơ`, and mixed case.
- Assert that the query `"nguyen van a"` matches `"Nguyễn Văn A"` and that an exact-diacritic query ranks the exact match first, if ranking is implemented.
- Run these against real PG with the `unaccent` extension (integration), never against an in-memory imitation.
