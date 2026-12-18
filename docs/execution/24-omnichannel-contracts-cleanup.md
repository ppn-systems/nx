# 24 — Clean up the omnichannel contracts: drop the `Omni` prefix, merge duplicates, move logic out

> **Type:** refactor
> **Scope:** `shared: omnichannel contracts` (contracts + every usage)
> **Depends on:** 16 and 20 merged; nothing else in flight that touches omnichannel code. 17, 18 and 19 run after this prompt.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `server/Nx.Domain/Nx.Domain.csproj`
> - `server/Nx.Domain/Omnichannel/**`
> - `server/Nx.Abstractions/**`
> - `server/Nx.Application/**`
> - `server/Nx.Infrastructure/**`
> - `server/Nx.Handlers/**`
> - `server/Nx.Host/**`
> - `satellites/Nx.Connector.Zalo/**`
> - `satellites/Nx.Connector.Messenger/**`
> - `satellites/Nx.FCM/**`
> - `client/Nx.Socket/**`
> - `app/Nx.Shell/**`
> - `ui/Nx.UI.Core/**`
> - `ui/Nx.UI.ViewModels/**`
> - `ui/Nx.UI.Components/**`
> - `tests/**`
> - `.agents/skills/omnichannel/**`
> - `docs/execution/24-omnichannel-contracts-cleanup.md`
>
> Outside `contracts/Nx.Contracts.Omnichannel/**`, `server/Nx.Domain/Omnichannel/**` and the `Nx.Domain.csproj` reference, a file may change **only** for the renames, merges and moves listed in Tasks. Any behaviour change is out of scope.

## Context

The product owner reviewed `contracts/Nx.Contracts.Omnichannel` on 2026-12-18. The verdict was that it has become cluttered, and they approved a one-time cleanup before v1 ships.

The problems:
- Every type carries a redundant `Omni` prefix, even though the namespace already scopes it.
- Two send packets and three reply types are duplicates.
- A 198-line logic class lives in what should be pure wire contracts.
- `Nx.Domain` keeps 11 hand-copied mirrors of the contract enums, because it never referenced `Nx.Contracts.Omnichannel`. Chat, Identity and Storage are all referenced directly. `AGENTS.md` says contract enums are used directly, with no duplicate wrapper enums.
- 33 files sit flat in the project root.

The approved approach: no release has shipped, so `WireProtocol.Version` stays `1`, and the golden wire manifest is regenerated for the omnichannel lines this one time. Opcode numbers do not change, except for the three removed ones below.

## Findings

- Verified: the project has 97 files: 33 in the root, 37 in `C2S/`, 27 in `S2C/` (`git ls-tree -r origin/master contracts/Nx.Contracts.Omnichannel`).
- Verified: dropping `Omni` from every type name collides with another `Nx.Contracts.*` type only for `OmniMessageWire` → `MessageWire` (`contracts/Nx.Contracts.Chat/MessageWire.cs`).
- Verified: the following share the same four fields `Status:OpStatus, MessageId:Guid, Seq:Int64, CreatedAtUnixMs:Int64`:
  - `SendOmniReplyReply` (0x4015)
  - `AddOmniInternalNoteReply` (0x4017)
  - `SendOmniQuotedReplyReply` (0x4061)
- Verified: `SendOmniQuotedReply` (0x4060) is `SendOmniReply` plus `QuotedMessageId`. Chat uses a single `SendMessage` with a `ReplyToMessageId` field (`contracts/Nx.Contracts.Chat/C2S/SendMessage.cs`). No handler or client uses 0x4060 or 0x4061: `git grep SendOmniQuotedReply` hits only contracts and the manifest.
- Verified: `contracts/Nx.Contracts.Omnichannel/OmniQuickReplyTemplate.cs` (198 lines: `TryValidate`, `Render`, `FirstName`, `FoldShortcut`, `IsValidShortcut`) is the only logic class in any contracts project. Its tests are in `tests/contracts/Nx.Contracts.Tests/OmniQuickReplyTemplateTests.cs`. Prompt 16 uses it on the server; re-check usages with `git grep OmniQuickReplyTemplate`.
- Verified: `server/Nx.Domain/Nx.Domain.csproj` references the Chat, Common, Identity and Storage contracts, but not Omnichannel.
- Verified: these Domain enums mirror contract enums with identical member names and values:

  | Domain enum (location) | Underlying type | Mirrors contract enum |
  |:--|:--|:--|
  | `ChannelAccountState` (`server/Nx.Domain/Omnichannel/ChannelAccountState.cs`) | `short` | `ChannelAccountState` (`byte`) |
  | `ChannelKind` (`ChannelKind.cs`) | `short` | `ChannelKind` (`byte`) |
  | `ConversationState` (`ConversationState.cs`) | `short` | `OmniConversationState` (`byte`) |
  | `OmniDeliveryState` | `short` | `OmniDeliveryState` (`byte`) |
  | `OmniMessageDirection` | `short` | `OmniMessageDirection` (`byte`) |
  | `ZaloQrLoginProgress` | `byte` | `ZaloQrLoginStatus` (`byte`) |
  | `RoutingMode`, `OnlinePolicy`, `VisibilityMode`, `OffHoursPolicy`, `AgentAvailability` (`server/Nx.Domain/Omnichannel/Routing/RoutingEnums.cs`) | `byte` | `OmniRoutingMode`, `OmniOnlinePolicy`, `OmniVisibilityMode`, `OmniOffHoursPolicy`, `OmniAgentAvailability` (all `byte`) |

  `ConnectorCommandKind`, `ConnectorCommandState` and `OutboundJobState` are internal pipeline states with no wire counterpart; they stay.
- Verified: `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:30-45` constrains only `Nx.*` server/satellite project references, not contracts references. `Nx.Domain` → `Nx.Contracts.Omnichannel` is allowed in the same way as `Nx.Contracts.Chat`.
- Verified: the golden manifest `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` lists fully-qualified type names, e.g. `0x4010 Nx.Contracts.Omnichannel.C2S.SyncOmniConversations | 0:Limit:Int32`. It is checked by `WireManifestGoldenTests.cs`.
- Suspected: Npgsql reads these columns as `smallint`. The store code casts them to Domain enums, e.g. `(ChannelKind)reader.GetInt16(i)`. Once the `short` mirrors are replaced by `byte` contract enums, reads must become `(ChannelKind)(byte)reader.GetInt16(i)` and parameters must be written as `(short)value`. Check every cast in `server/Nx.Infrastructure/Persistence/*Omnichannel*`, `*Routing*` and `*Connector*`.

## Tasks

1. **Rename (drop `Omni`).** In `contracts/Nx.Contracts.Omnichannel`, rename every type and file whose name contains `Omni`, using these rules:
   - Delete the token `Omni` (e.g. `SyncOmniConversations` → `SyncConversations`, `OmniConversationWire` → `ConversationWire`, `OmniTagsChangedEvent` → `TagsChangedEvent`).
   - Exceptions:
     - `OmniMessageWire` → `ChannelMessageWire`
     - `OmniMessageEvent` → `ChannelMessageEvent`
     - `OmnichannelOpCode` keeps its name; it matches `ChatOpCode`.
   - Rename the opcode constants in `OmnichannelOpCode` the same way. Their numeric values do not change.
   - Update every usage in the declared paths, including local variable and method names that only echo the type name where that is mechanical (e.g. `SubscribeOmniMessages` may stay). Do not rename server-internal Domain/Abstractions types such as `OmniConversationRecord`, `OmniMessageRecord`, `IOmnichannelStore` or `IOmnichannelService`: Chat already has `MessageRecord`, so they keep their prefix.
   - Record the full old → new mapping as a table in `.agents/skills/omnichannel/reference/contract-names.md` (new file). Update other `Omni*` contract names in `.agents/skills/omnichannel/**` to match.
2. **Merge duplicate packets.**
   - Add `public Guid QuotedMessageId { get; set; }` to `SendReply` (ex-`SendOmniReply`, 0x4014) as the next `SerializeOrder`. `Guid.Empty` means no quote.
   - Delete `SendOmniQuotedReply` (0x4060) and `SendOmniQuotedReplyReply` (0x4061).
   - Replace `SendOmniReplyReply` and `AddOmniInternalNoteReply` with one reply type, `PostMessageReply` (opcode `0x4015`, the same four fields). Both `SendReply` (0x4014) and `AddInternalNote` (0x4016) return it. Opcode `0x4017` is removed.
   - The server handler for `SendReply` must reject a non-empty `QuotedMessageId` with `OpStatus.Invalid` until prompt 19 implements quoting. Add a test for that rejection.
3. **Move logic out of contracts.**
   - Move `OmniQuickReplyTemplate` to `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs` (`public static class QuickReplyTemplateRenderer`, same members and behaviour).
   - Move its tests to `tests/server/Nx.Application.Tests/QuickReplyTemplateRendererTests.cs` and delete the contracts copy and its tests.
   - Prompt 16 reached the template through an indirection because `Nx.Application` could not reference the Omnichannel contracts: interface `IOmniQuickReplyRules` in `Nx.Abstractions`, implemented in `Nx.Handlers` by delegating to the contract class, plus a copy in `tests/server/Nx.Server.TestDoubles`. After the move the services call `QuickReplyTemplateRenderer` directly: delete that interface, its `Nx.Handlers` implementation, its registration in `Startup.cs`/`Program.cs` and the test-double copy.
   - If a client project uses it, open a `blocked` issue rather than duplicating it.
4. **Delete the Domain mirror enums.**
   - Add `<ProjectReference Include="..\..\contracts\Nx.Contracts.Omnichannel\Nx.Contracts.Omnichannel.csproj" />` to `server/Nx.Domain/Nx.Domain.csproj`.
   - Delete the 11 mirror enums listed in Findings and use the contract enums everywhere instead.
   - Remove the now-pointless casts in the wire mappers.
   - Fix the `smallint` reads and writes as described in Findings.
   - Keep `ConnectorCommandKind`, `ConnectorCommandState` and `OutboundJobState`.
5. **Folders.**
   - Inside `contracts/Nx.Contracts.Omnichannel`, move the root-level enum and wire files into feature folders: `Accounts/`, `Inbox/`, `Routing/`, `Tags/`, `QuickReplies/`, `Contacts/`. Keep `C2S/` and `S2C/` as they are, and keep `OmnichannelOpCode.cs` at the root.
   - **Do not change namespaces.** A type in a folder keeps namespace `Nx.Contracts.Omnichannel`. Add or keep an `.editorconfig`-compatible suppression if an analyzer demands folder-matching namespaces; check `Directory.Build.props` and the existing analyzers first. If an analyzer forbids this, skip the move and say so in the PR body.
6. **Wire manifest.**
   - Regenerate only the omnichannel lines (`0x40xx`/`0x48xx`) of `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`, using the test's own update mechanism if it has one.
   - Every non-omnichannel line must be byte-identical to master.
   - `WireProtocol.Version` stays `1`.
   - Add one line to the PR body: "One-time pre-release omnichannel contract cleanup approved by the product owner on 2026-12-18."
7. **Guard.** Add `tests/contracts/Nx.Contracts.Tests/OmnichannelContractHygieneTests.cs` with:
   - `NoOmnichannelContractTypeHasOmniPrefix`: reflection over the contracts assembly *in a test project* is allowed. No public type in namespace `Nx.Contracts.Omnichannel` (or `.C2S`/`.S2C`) has a name starting with or containing `Omni`, except `OmnichannelOpCode`.
   - `OmnichannelContractsHaveNoLogicClasses`: the only public static class in the assembly is `OmnichannelOpCode`.

## Constraints

- Load `nalix-core`, `omnichannel`, `csharp-aot`, `testing`, `review-gates` and `do-not-do`.
- Pure refactor: no behaviour change, no SQL schema change and no new migration. The only new runtime behaviour is the `QuotedMessageId` rejection in Task 2.
- C# conventions:
  - 2-line PPN Systems Apache-2.0 header; explicit types (no `var`); `this.` on instance members.
  - No reflection in production code (the reflection tests in Task 7 are test-only).
  - No `System.Security.Cryptography` in `server/`.
- **Plausible wrong fix 1:** keeping the Domain mirrors and adding a parity test. The owner asked for the duplicates to go.
- **Plausible wrong fix 2:** renumbering opcodes to close the gaps left by 0x4017, 0x4060 and 0x4061. Leave the gaps.
- **Plausible wrong fix 3:** changing namespaces to match the new folders. That multiplies the diff in every consumer.
- Do the rename with an IDE-grade tool or careful scripted `git mv` + `sed` with word boundaries, then rebuild every project. Do not hand-edit 900 occurrences.
- Stay strictly inside `Declared paths`. Any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "\bOmni[A-Z][A-Za-z]*" -- contracts/Nx.Contracts.Omnichannel` returns only `OmnichannelOpCode`.
- [ ] `git grep -n "SendOmniQuotedReply\|AddOmniInternalNoteReply\|SendOmniReplyReply\|OmniQuickReplyTemplate"` returns nothing outside `docs/execution/`.
- [ ] `server/Nx.Domain/Omnichannel` contains no enum whose members duplicate a contract enum. `git grep -n "enum " -- server/Nx.Domain/Omnichannel` lists only `ConnectorCommandKind`, `ConnectorCommandState` and `OutboundJobState`.
- [ ] Opcodes 0x4017, 0x4060 and 0x4061 are absent from `OmnichannelOpCode.cs` and the manifest. Every other omnichannel opcode keeps its number. Every non-omnichannel manifest line is unchanged (`git diff origin/master -- tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` touches only `0x40`/`0x48` lines).
- [ ] `SendReply` with a non-empty `QuotedMessageId` returns `PostMessageReply.Status == OpStatus.Invalid` (new test). The existing reply and note WebSocket tests pass with `PostMessageReply`.
- [ ] `OmnichannelContractHygieneTests` (both tests) and `QuickReplyTemplateRendererTests` pass.
- [ ] `.agents/skills/omnichannel/reference/contract-names.md` lists every renamed type, old → new.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
```

## Out of scope

- Renaming server-internal `Omni*` records, stores or services.
- Implementing quoted replies (prompt 19), or any new opcode or event.
- Adding, removing or emitting S2C events (`0x4805`–`0x4807` stay defined for prompts 16 and 17).
- Any change to Chat, Identity, Storage or Common contracts.
