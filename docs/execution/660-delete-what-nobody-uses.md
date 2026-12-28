# 660 — Delete what nobody uses

- **Type:** refactor (all areas)
- **Scope:** members, enum values, parameters, references and tests without a user
- **Depends on:** 651, 653, 655, 656 (merged before this starts)
- **Declared paths:** `contracts/`, `server/`, `satellites/`, `socket/`, `ui/`, `app/`, `installer/`, `wasm/`, `tests/`, `docs/deploy/messenger-webhook.md`

## Findings

A search over all file types found these without a production reader or producer. Search again before each deletion; the tree has moved.

- **Never used:** `wasm/Nx.Web/wwwroot/img/nav-sessions.svg`; `ToastKind` (only success is shown; keep the class name `toast--success`); `IdentityAuthFailure.PasswordChangeRequired` and `InsufficientRolePriority` with their mappings and texts; `SessionRevokeReason.OrganizationSuspended` and `RoleChanged`; `MediaDownloadFailure.UnsupportedType`.
- **Always the same value:** `canSeeAll` of `VisibilityPolicy`, the anchor of `MessageTimelineViewModel.KeepPlace` and of `PlaceKeepingRequested`, `registerWindowsStartup` of `PackageDeploymentService` with `IStartupRegistrar.SetEntry`.
- **Written, never read:** `OmnichannelMergeCandidateViewModel.ConversationCount`, `FriendRequestItemViewModel.IsIncoming`, `ConversationListItemViewModel.IsPrivateChannel`, `FriendContactItem.FriendedAtUtc`, `StorageUsageSnapshot.DriveOtherAppsBytes`, `ChatAttachmentPreview.PreviewTitle` and `PreviewSummary`, `OmnichannelStores.MessageStates`, `ConversationSummary.HasPhone` and `LastOutboundAt`, `PushDeviceRecord.InvalidatedAt`, `OutboundJobRecord.LastError`, `ContactProfile.ProviderDisplayName` and `PhoneSource`, `OverseeViewModel.OpenOverseeRoomAsync`, and in `socket/Nx.Socket`: `AcknowledgedAt` of the privacy notice, `AuthorMemberId` of announcements, `ConversationIds` of channel contacts, `IsCallerMember` of administered rooms, `MetadataVersion` of the room list push, `OriginalFileName` of the download ticket, `SubjectId` of the contacts push.
- **Only null-checked:** the `routing` parameter of the command and friend-request services in `OmnichannelComposition.cs`, with its two callers in `PostgresHost.cs` (note on #860).
- **For versions that are gone:** `LEGACY_ENTRY_KEY` and `purgeLegacy` in `session.js` with their test, `Load_IgnoresLegacyPageTokensListVariable` and the sentence about the retired secret in `messenger-webhook.md`.
- **A cache without effect:** the weak cache of `BitmapDecoder`, used by `ClipboardService`, unless prompt 652 has already removed it.
- **References:** `Nx.Domain` twice in `Nx.Web.Tests.csproj`; packages without a user in `Nx.Connector.Zalo.Tests` (AWSSDK.S3), `Nx.Satellites.Runtime.Tests` (Logging.Abstractions), `Nx.Host.Tests` (Testcontainers.PostgreSql), `Nx.Socket.Tests` (NSubstitute, TimeProvider.Testing).
- **Tests a stronger one covers:** `Cap_IsSixHours`, `Direct_IsUser`, and the pins of enum numbers in `Nx.Contracts.Tests` that the golden manifest holds as name and value. `RoomNotifyLevelContractTests` is not covered: it stays.
- `DeadCodeGuardTests` looks at neither properties, constants, enum members nor parameters, and counts a test as a user. That is why all this could stay.

## Decided

1. Delete all of it, down to the SQL column list and the test that only read it. A wire field stays unless both its ends are deleted here; then the golden files change with it.
2. The guard learns to find properties and enum members that production never reads. Exceptions are named one by one with a reason, as in the guard today.
3. `CiTestShardTests` also asserts that it parsed as many shards as the `test` job has `- shard:` lines (note on #857: an entry with a comment or another key order is not seen, so a project could run in two shards unnoticed).
4. `PublishQuickRepliesChanged_PersonalScope_...` also asserts the `Scope` of the packet (note on #860: nothing notices when it is left at 0).
5. Portal (notes on #862): `ReconnectingPage.Dispose` takes the busy key back also when `Dispose(true)` throws; tests notice when `ChannelRouting` drops `base.Dispose(disposing)` or `TagsScreen.Dispose` keeps its push subscription.

## Definition of done

- The PR lists each item: deleted, or kept with the reader that was found. It gives the lines removed.
- The extended guard fails on a planted property and a planted enum member, and passes on the tree.
- No test is deleted without naming in the PR the one that covers it.

## Constraints

- Prompts 652 (pictures, #866), 654 (what is on screen, #868) and 661 (migrations, #867) are open. Where an item lies in a file they change, do it last, after merging master with them in it.
- `WireProtocol.Version` follows the `wire-and-handlers` skill.
- Audit columns, the paths that read older encrypted files, `MapLegacyToRoleSlugs`, the settings of customer routing and the state of a conversation are not part of this.
- The names of enum numbers never move: a removed number is not given to something else.

## Verification

Every test project of the touched areas and `Nx.Architecture.Tests` in full; the smoke script of the portal.

## Out of scope

Database columns and indexes (659), old prompts under `docs/execution`.
