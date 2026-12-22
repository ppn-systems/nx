# 368 — Feature folders for the Chat, Identity and Common contracts

> **Type:** refactor
> **Scope:** `contracts`
> **Depends on:** none
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/**` except `C2S/` and `S2C/`
> - `contracts/Nx.Contracts.Identity/**` except `C2S/` and `S2C/`
> - `contracts/Nx.Contracts.Common/**` except `C2S/` and `S2C/`
> - `.agents/skills/**` (only lines that name the path of a moved file)
> - `docs/**` except `docs/execution/**` (only lines that name the path of a moved file)

## Context

`Nx.Contracts.Omnichannel` groups its enums and wire records in feature folders, and its types keep one public namespace. `Nx.Contracts.Chat` and `Nx.Contracts.Identity` still keep all of theirs at the project root, which is hard to read. The owner asked for the same layout.

## Findings

- Verified: `contracts/Nx.Contracts.Omnichannel/.editorconfig` turns off `IDE0130` for the project and explains why: folders group files only, and the namespace stays the same, so consumers need no extra `using`.
- Verified: no project has explicit `Compile` items for these files; the SDK default globs find them in subfolders.
- Verified: `SidebarMessageSearchGuardTests` reads `contracts/Nx.Contracts.Chat/ChatOpCode.cs`, and `RoomSharingBlockedStructureTests` reads a file in `C2S/`. Neither path changes here.
- Verified: `Nx.Contracts.Storage` has two files at its root. It needs no folders.
- Suspected: skill files or documents name the old path of a moved file. Search for each moved file name.

## Tasks

1. Move with `git mv`, changing no content and no namespace:

   | Project | Folder | Files |
   |:--|:--|:--|
   | Chat | `Contacts/` | `ContactsChangeKind`, `FriendContactWire`, `FriendRequestSource`, `FriendRequestSourceNames`, `FriendRequestWire` |
   | Chat | `Labels/` | `ConversationLabelWire` |
   | Chat | `Messages/` | `MessageKind`, `MessageWire`, `ReactionEmoji`, `ReactionWire`, `RoomTimelineEventKind` |
   | Chat | `Rooms/` | `MutualGroupWire`, `NotifyLevel`, `OverseeRoomWire`, `RoomInvitationWire`, `RoomKind`, `RoomListChangeKind`, `RoomMemberPermissions`, `RoomMemberRole`, `RoomMemberWire`, `RoomPostPolicy`, `RoomSummaryWire` |
   | Chat | `Board/` | `RoomBoardItemKind`, `RoomBoardItemWire` |
   | Identity | `Audit/` | `AuditAction`, `AuditEntryWire`, `AuditTargetKind` |
   | Identity | `DataSubjects/` | `DataSubjectRequestKind`, `DataSubjectRequestStatus`, `DataSubjectRequestWire` |
   | Identity | `Members/` | `AdminMemberWire`, `MemberGender`, `MemberProfileWire`, `MemberStatus`, `OrganizationMemberWire` |
   | Identity | `Roles/` | `OrganizationCapabilities`, `OrganizationRole`, `OrganizationRoleDefinitionWire`, `RoleGrantWire` |
   | Identity | `Units/` | `OrganizationUnitWire` |
   | Identity | `Push/` | `PushDevicePlatform`, `PushDeviceProvider` |
   | Identity | `Sessions/` | `DeviceSessionWire`, `IdentityAuthFailure`, `SessionPrincipalWire`, `SessionRevokeReason` |
   | Common | `Wire/` | `WireBounds`, `WireHelloStatus`, `WireProtocol` |
   | Common | `Server/` | `ServerKeyFingerprint`, `ServerProbeStatus` |

   The opcode files, and in Common also `ClientPlatform`, `MutationResult`, `OpStatus`, `OrganizationUnitKind` and `RoomSettingsAccess`, stay at the root.
2. Add an `.editorconfig` to the Chat, Identity and Common projects with the same rule and a comment that names their folders and namespace.
3. Update documentation lines that name an old path.

## Constraints

- `nalix-core`, `csharp-aot`, `do-not-do`.
- Files only move. Namespaces, type names, opcodes, manifests and bounds files do not change, so `Nx.Contracts.Tests` passes without an edit.
- Plausible wrong fixes: changing namespaces to match the folders, which forces new `using` lines across the solution; moving `C2S/` or `S2C/` files; editing `Nx.Contracts.Omnichannel`, which prompt 361 is changing.
- If another prompt added a root file that the table does not list, leave it and note it in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Every moved `.cs` file shows as a 100% rename in `git diff -M --summary origin/master...HEAD`.
- [ ] The root of `Nx.Contracts.Chat` and of `Nx.Contracts.Identity` has only its opcode `.cs` file.
- [ ] No file under `tests/` changed.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Packets in `C2S/` and `S2C/`, `Nx.Contracts.Omnichannel`, `Nx.Contracts.Storage`, and any rename of a type.
