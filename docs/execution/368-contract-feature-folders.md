# 368 — Feature-first folders for the Chat, Identity and Common contracts

> **Type:** refactor
> **Scope:** `contracts`
> **Depends on:** none
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/**`
> - `contracts/Nx.Contracts.Identity/**`
> - `contracts/Nx.Contracts.Common/**`
> - `tests/architecture/Nx.Architecture.Tests/RoomSharingBlockedStructureTests.cs` (only the path of `SetRoomBlockSharing.cs`)
> - `.agents/skills/**` and `docs/**` except `docs/execution/**` (only lines that name the path of a moved file)

## Context

The contracts are organized by direction first: `C2S/` and `S2C/` hold every feature in one long list, and the enums and wire records lie at the project root. To read one feature you open three places. The owner decided (2026-12-22) on feature-first folders:

```
Nx.Contracts.<Module>/
  <Module>OpCode.cs          single opcode registry, stays at the root
  <Feature>/                 enums and wire records of the feature
  <Feature>/C2S/             its client packets
  <Feature>/S2C/             its replies and events
```

This prompt moves the files. A later prompt applies the same layout to `Nx.Contracts.Omnichannel` and makes namespaces match the folders, once no other prompt is editing the consumers.

## Findings

- Verified: `contracts/Nx.Contracts.Omnichannel/.editorconfig` turns off `IDE0130` because its folders group files only. The same rule is needed here until the later prompt.
- Verified: no project has explicit `Compile` items; the SDK default globs find files in subfolders.
- Verified: contract tests find packets by reflection on the namespaces `.C2S` and `.S2C`, not by path.
- Verified: `SidebarMessageSearchGuardTests` reads `ChatOpCode.cs`, which does not move. `RoomSharingBlockedStructureTests` reads `C2S/SetRoomBlockSharing.cs`, which does.
- Verified: `Nx.Contracts.Storage` has seven `.cs` files for one feature. It needs no folders.
- Suspected: skill files or documents name the old path of a moved file. Search for each moved file name.

## Tasks

1. Move with `git mv`, changing no content and no namespace. The last two columns move into `<Feature>/C2S/` and `<Feature>/S2C/`.

   | Project | Folder | At the folder root | From `C2S/` | From `S2C/` |
   |:--|:--|:--|:--|:--|
   | Chat | `Contacts/` | `ContactsChangeKind`, `FriendContactWire`, `FriendRequestSource`, `FriendRequestSourceNames`, `FriendRequestWire` | `CancelFriendRequest`, `RemoveFriend`, `RespondFriendRequest`, `SendFriendRequest`, `SetStrangerMessagingPrivacy`, `SyncContacts` | `ContactsChangedEvent`, `SendFriendRequestReply`, `SyncContactsReply` |
   | Chat | `Labels/` | `ConversationLabelWire` | `DeleteConversationLabel`, `SetRoomConversationLabels`, `SyncConversationLabels`, `UpsertConversationLabel` | `ConversationLabelsChangedEvent`, `SyncConversationLabelsReply`, `UpsertConversationLabelReply` |
   | Chat | `Messages/` | `MessageKind`, `MessageWire`, `ReactionEmoji`, `ReactionWire`, `RoomTimelineEventKind` | `ClearRoomHistory`, `EditMessage`, `GetRoomHistory`, `GetRoomReadStates`, `HideMessageForMe`, `MarkRoomRead`, `RecallMessage`, `RemoveReaction`, `SearchRoomMessages`, `SendMessage`, `SetMessagePinned`, `SetReaction`, `SetTyping`, `SyncRoom` | `GetRoomHistoryReply`, `GetRoomReadStatesReply`, `RoomReadReceiptEvent`, `RoomTimelineEvent`, `RoomTypingEvent`, `SearchRoomMessagesReply`, `SendMessageReply`, `SyncRoomReply` |
   | Chat | `Rooms/` | `MutualGroupWire`, `NotifyLevel`, `RoomInvitationWire`, `RoomKind`, `RoomListChangeKind`, `RoomMemberPermissions`, `RoomMemberRole`, `RoomMemberWire`, `RoomPostPolicy`, `RoomSummaryWire` | `AddRoomMembers`, `CreateChannel`, `DeleteRoom`, `JoinPublicChannel`, `LeaveRoom`, `ListMutualGroups`, `ListRoomMembers`, `OpenDirectRoom`, `RemoveRoomMember`, `RespondRoomInvitation`, `SendRoomInvitation`, `SetRoomBlockSharing`, `SetRoomMemberRole`, `SetRoomNotifyLevel`, `SetRoomPreference`, `SyncRooms`, `UpdateRoomManagement`, `UpdateRoomProfile` | `ListMutualGroupsReply`, `ListRoomMembersReply`, `OpenRoomReply`, `RoomListChangedEvent`, `SyncRoomsReply` |
   | Chat | `Board/` | `RoomBoardItemKind`, `RoomBoardItemWire` | `DeleteRoomBoardItem`, `ListRoomBoardItems`, `UpsertRoomBoardItem` | `ListRoomBoardItemsReply`, `UpsertRoomBoardItemReply` |
   | Chat | `Oversee/` | `OverseeRoomWire` | `ListOverseeRooms`, `ReadOverseeRoomHistory` | `ListOverseeRoomsReply`, `ReadOverseeRoomHistoryReply` |
   | Identity | `Audit/` | `AuditAction`, `AuditEntryWire`, `AuditTargetKind` | `ListAuditLog` | `ListAuditLogReply` |
   | Identity | `DataSubjects/` | `DataSubjectRequestKind`, `DataSubjectRequestStatus`, `DataSubjectRequestWire` | `CreateDataSubjectRequest`, `GetDataSubjectExportDownload`, `ListDataSubjectRequests` | `CreateDataSubjectRequestReply`, `GetDataSubjectExportDownloadReply`, `ListDataSubjectRequestsReply` |
   | Identity | `Members/` | `AdminMemberWire`, `MemberGender`, `MemberProfileWire`, `MemberStatus`, `OrganizationMemberWire` | `GetMemberProfile`, `ListMembersForAdmin`, `ListOrganizationMembers`, `ProvisionMember`, `ResetMemberPassword`, `SetMemberDisabled`, `UpdateMemberByAdmin`, `UpdateOwnProfile` | `GetMemberProfileReply`, `ListMembersForAdminReply`, `ListOrganizationMembersReply`, `ProvisionMemberReply`, `UpdateOwnProfileReply` |
   | Identity | `Privacy/` | (none) | `AcknowledgePrivacyNotice`, `GetPrivacyNoticeStatus` | `GetPrivacyNoticeStatusReply` |
   | Identity | `Push/` | `PushDevicePlatform`, `PushDeviceProvider` | `RegisterPushDevice`, `UnregisterPushDevice` | `RegisterPushDeviceReply` |
   | Identity | `Roles/` | `OrganizationCapabilities`, `OrganizationRole`, `OrganizationRoleDefinitionWire`, `RoleGrantWire` | `DeleteOrganizationRole`, `ListOrganizationRoles`, `SetMemberRoles`, `UpsertOrganizationRole` | `ListOrganizationRolesReply`, `MemberPermissionsChangedEvent`, `UpsertOrganizationRoleReply` |
   | Identity | `Sessions/` | `DeviceSessionWire`, `IdentityAuthFailure`, `SessionPrincipalWire`, `SessionRevokeReason` | `AuthenticateSession`, `ChangeOwnPassword`, `ListMemberDeviceSessions`, `RevokeDeviceSession`, `SignInWithPassword`, `SignOutSession` | `AuthenticateSessionReply`, `ListMemberDeviceSessionsReply`, `SessionRevokedEvent`, `SignInWithPasswordReply` |
   | Identity | `Settings/` | (none) | `GetOrganizationChatSettings`, `SetChatReceiptsEnabled` | `GetOrganizationChatSettingsReply` |
   | Identity | `Units/` | `OrganizationUnitWire` | `DeleteOrganizationUnit`, `ListOrganizationUnitMembers`, `ListOrganizationUnits`, `SetOrganizationUnitMembers`, `UpsertOrganizationUnit` | `ListOrganizationUnitMembersReply`, `ListOrganizationUnitsReply`, `SetOrganizationUnitMembersReply`, `UpsertOrganizationUnitReply` |
   | Common | `Wire/` | `WireBounds`, `WireHelloStatus`, `WireProtocol` | `WireHello` | `WireHelloReply` |
   | Common | `Server/` | `ServerKeyFingerprint`, `ServerProbeStatus` | (none) | (none) |

   The opcode files, and in Common also `ClientPlatform`, `MutationResult`, `OpStatus`, `OrganizationUnitKind` and `RoomSettingsAccess`, stay at the root. No top-level `C2S/` or `S2C/` folder remains in the three projects.
2. Add an `.editorconfig` to each of the three projects that turns off `IDE0130`, with a comment that describes the layout and says the namespaces follow in a later prompt.
3. Update the path in `RoomSharingBlockedStructureTests` and the documentation lines that name an old path.

## Constraints

- `nalix-core`, `csharp-aot`, `do-not-do`.
- Files only move. Namespaces, type names, opcodes, manifests and bounds files do not change, so `Nx.Contracts.Tests` passes without an edit.
- Plausible wrong fixes: changing namespaces now, which would touch hundreds of files that other prompts are editing; splitting the opcode registry per feature; editing `Nx.Contracts.Omnichannel`, which prompt 361 is changing.
- Prompt 367 may edit or delete `RoomSharingBlockedStructureTests.cs` at the same time. Change only the path line.
- If another prompt added a file that the table does not list, leave it and note it in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Every moved `.cs` file shows as a 100% rename in `git diff -M --summary origin/master...HEAD`.
- [ ] The root of `Nx.Contracts.Chat` and of `Nx.Contracts.Identity` has only its opcode `.cs` file.
- [ ] `git ls-files contracts/Nx.Contracts.{Chat,Identity,Common}/C2S contracts/Nx.Contracts.{Chat,Identity,Common}/S2C` prints nothing.
- [ ] No file under `tests/contracts` changed.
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

- Namespaces, `Nx.Contracts.Omnichannel`, `Nx.Contracts.Storage`, and any rename of a type.
