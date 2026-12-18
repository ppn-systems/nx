# 7 — Define the omnichannel (Zalo-first) wire contracts in `Nx.Contracts.Omnichannel`

> **Type:** feat
> **Scope:** `shared: contracts` (omnichannel band `0x4000–0x4FFF`)
> **Depends on:** none
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ProtocolContractGuardTests.cs`
> - `docs/execution/7-omnichannel-wire-contracts.md`

## Context

`contracts/Nx.Contracts.Omnichannel` is an empty project (only a `.csproj`). The Zalo inbox needs packets for: connecting a Zalo personal account by QR, listing channel accounts and their health, syncing customer conversations and their messages, replying, writing internal notes, assigning, changing state, and server pushes for new messages / conversation changes / QR progress / account status. This prompt adds **only** the contracts and the golden manifest lines; handlers (Host) and the client come later. All additions are new packets with new opcodes — additive, so **no** `WireProtocol.Version` bump (`review-gates` "Protocol version rules").

## Findings

- Verified: the project contains only `Nx.Contracts.Omnichannel.csproj` referencing `Nx.Contracts.Common` — `contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj:1-7`. It is already referenced by `app/Nx.Socket/Nx.Socket.csproj:17` and the contract/architecture tests.
- Verified: packet pattern = `[Packet] [GenerateFormatter] [SerializePackable(SerializeLayout.Explicit)] public sealed partial class X : PacketBase<X>, IPacketStaticOpcode` with `StaticOpCode` and `[SerializeOrder(n)]` properties — `contracts/Nx.Contracts.Chat/C2S/AddRoomMembers.cs:14-28`; nested wire types use `[GenerateFormatter] [SerializePackable(SerializeLayout.Explicit)]` and a `public static T Create() => new();` factory — `contracts/Nx.Contracts.Chat/ConversationLabelWire.cs:12-37`.
- Verified: opcode classes are append-only `public static class *OpCode` with `const ushort` and XML docs — `contracts/Nx.Contracts.Chat/ChatOpCode.cs:10-40`; C2S requests use even opcodes and their `*Reply` the next odd one (`0x2000`/`0x2001`); unsolicited server events live in a high sub-band (`RoomTimelineEvent = 0x2800` … `ContactsChangedEvent = 0x2803`, `ChatOpCode.cs:163-172`); writes without data reply with `MutationResult` (`SharedOpCode.MutationResult = 0x7F00`).
- Verified: `tests/contracts/Nx.Contracts.Tests/WireManifestGoldenTests.cs` reflects every `IPacket` type from the contract assemblies into lines `0xOPCODE FullTypeName | n:Name:Type | …` and compares with `wire-manifest.v1.txt` (85 lines today).
- Verified: the band `0x4000–0x4FFF` is reserved for `OmnichannelOpCode` — `.agents/skills/omnichannel/SKILL.md` ("App commands go over Nalix packets").
- Verified: schema values used by prompt 6 (keep enum numbers identical): `ChannelKind` 1 zalo_personal, 2 facebook_page; `ChannelAccountState` 1 connecting, 2 active, 3 degraded, 4 needs_relogin, 5 disabled; `ConversationState` 1 open, 2 pending, 3 resolved; `OmniMessageDirection` 1 inbound, 2 outbound, 3 internal_note; delivery 0 none, 1 pending, 2 sent, 3 failed; QR status mirrors Zalo.Net `ZaloLoginStatus` (Pending, Scanned, Connected, Expired, Declined, Failed, NotFound) plus `Starting`.
- Suspected: `ProtocolContractGuardTests` enforces naming/opcode-band rules per assembly; extend it with the omnichannel band if it lists assemblies explicitly.

## Tasks

1. Enums (each `: byte`, explicit values, XML docs) in `contracts/Nx.Contracts.Omnichannel/`: `ChannelKind`, `ChannelAccountState`, `OmniConversationState`, `OmniMessageDirection`, `OmniDeliveryState`, `ZaloQrLoginStatus` (`Starting = 0, Pending = 1, Scanned = 2, Connected = 3, Expired = 4, Declined = 5, Failed = 6, NotFound = 7, Cancelled = 8`).
2. `OmnichannelOpCode` (`public static class`, append-only) with exactly:
   - `StartZaloQrLogin = 0x4000` / `StartZaloQrLoginReply = 0x4001`
   - `CancelZaloQrLogin = 0x4002` (→ `MutationResult`)
   - `ListChannelAccounts = 0x4004` / `ListChannelAccountsReply = 0x4005`
   - `DisconnectChannelAccount = 0x4006` (→ `MutationResult`)
   - `ReconnectChannelAccount = 0x4008` (→ `MutationResult`)
   - `SyncOmniConversations = 0x4010` / `SyncOmniConversationsReply = 0x4011`
   - `SyncOmniConversation = 0x4012` / `SyncOmniConversationReply = 0x4013`
   - `SendOmniReply = 0x4014` / `SendOmniReplyReply = 0x4015`
   - `AddOmniInternalNote = 0x4016` / `AddOmniInternalNoteReply = 0x4017`
   - `SetOmniConversationAssignees = 0x4018` (→ `MutationResult`)
   - `SetOmniConversationState = 0x401A` (→ `MutationResult`)
   - `MarkOmniConversationRead = 0x401C` (→ `MutationResult`)
   - Events: `ZaloQrLoginUpdatedEvent = 0x4800`, `ChannelAccountStatusChangedEvent = 0x4801`, `OmniMessageEvent = 0x4802`, `OmniConversationChangedEvent = 0x4803`.
3. Wire types: `ChannelAccountWire(ChannelAccountId Guid, Kind ChannelKind, DisplayName string, State ChannelAccountState, StateReason string, LastConnectedAtUnixMs long)` — no session material, no phone, no external uid; `OmniConversationWire(ConversationId, ChannelAccountId, Channel ChannelKind, ContactId, ContactDisplayName, ContactAvatarObjectId Guid, State, LastSeq long, LastReadSeq long, UnreadCount int, LastMessageAtUnixMs long, LastMessagePreview string, AssigneeMemberIds Guid[], LastInboundAtUnixMs long)`; `OmniMessageWire(MessageId, ConversationId, Seq long, Direction, SenderMemberId Guid, ClientMessageId Guid, Body string, AttachmentObjectId Guid, AttachmentFileName string, AttachmentContentType string, AttachmentSizeBytes long, DeliveryState, CreatedAtUnixMs long)`.
4. Packets under `C2S/` and `S2C/` (fields in this order):
   - `StartZaloQrLogin()` (no fields) → `StartZaloQrLoginReply(Status OpStatus, LoginId Guid)`.
   - `CancelZaloQrLogin(LoginId Guid)`.
   - `ListChannelAccounts()` → `ListChannelAccountsReply(Status, Accounts ChannelAccountWire[])`.
   - `DisconnectChannelAccount(ChannelAccountId)`, `ReconnectChannelAccount(ChannelAccountId)`.
   - `SyncOmniConversations(Limit int)` → `SyncOmniConversationsReply(Status, Conversations OmniConversationWire[])`.
   - `SyncOmniConversation(ConversationId, AfterSeq long, Limit int)` → `SyncOmniConversationReply(Status, ConversationId, HeadSeq long, Limited bool, Messages OmniMessageWire[])`.
   - `SendOmniReply(ConversationId, ClientMessageId Guid, Body string, AttachmentObjectId Guid)` → `SendOmniReplyReply(Status, MessageId, Seq long, CreatedAtUnixMs long)`.
   - `AddOmniInternalNote(ConversationId, ClientMessageId, Body)` → `AddOmniInternalNoteReply(Status, MessageId, Seq, CreatedAtUnixMs)` (separate packet on purpose — a note can never be expressed as a reply).
   - `SetOmniConversationAssignees(ConversationId, AssigneeMemberIds Guid[])`, `SetOmniConversationState(ConversationId, State OmniConversationState)`, `MarkOmniConversationRead(ConversationId, UpToSeq long)`.
   - Events: `ZaloQrLoginUpdatedEvent(LoginId, Status ZaloQrLoginStatus, QrImagePngBase64 string, ExpiresAtUnixMs long, ChannelAccountId Guid, DisplayName string)`; `ChannelAccountStatusChangedEvent(Account ChannelAccountWire)`; `OmniMessageEvent(Message OmniMessageWire)`; `OmniConversationChangedEvent(Conversation OmniConversationWire)`.
5. Regenerate the golden manifest by running `WireManifestGoldenTests` the way the test file documents (or append the exact lines it reports as missing); the diff to `wire-manifest.v1.txt` must be **append-only** (no existing line changes).

## Constraints

- `nalix-core`: Nalix source-generated serializers only; explicit layout; opcodes unique within the band; replies use `*Reply`, events `*Event`; no `WireProtocol.Version` change (additive).
- `omnichannel`: no session material, external uids, phone numbers or provider URLs on the wire; internal notes have their own packet.
- `csharp-aot`: header, explicit types, no reflection in production code (tests may reflect), zero warnings. Never prefix type names with `Nx`.
- Plausible wrong fix: reusing chat packets (`SendMessage` with an `IsInternalNote` flag) — this lets a note slip into the outbound path; separate packets enforce it in the type system.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `OmnichannelOpCode` contains exactly the opcodes in Task 2 and no packet in the assembly uses an opcode outside `0x4000–0x4FFF`.
- [ ] `git diff origin/master -- tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` shows only added lines, one per new packet (21 packets).
- [ ] `WireProtocol.Version` is unchanged (`1`).
- [ ] `WireManifestGoldenTests` and `ProtocolContractGuardTests` pass.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build app/Nx.Socket/Nx.Socket.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Handlers, Host workers, Zalo connector, client socket methods (later prompts).
- Messenger-specific packets (24 h window), tags, quick replies, routing settings.
- Push-token registration packets (Nx.FCM prompt).
