// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>The members <see cref="DeadMemberGuardTests"/> lets stay, each one with the reason.</summary>
internal static class DeadMemberAllowList
{
    /// <summary>Whether a property may stay unread for what it is, without an entry of its own.</summary>
    public static bool AllowsByRule(Type type, string property)
    {
        string space = type.Namespace ?? string.Empty;

        // Every request carries its whole context, filled from the authenticated connection.
        if (type.FullName == "Nx.Abstractions.Context.RequestContext")
        {
            return true;
        }

        // Every typed identifier has the same shape.
        if (space == "Nx.Domain.Identifiers")
        {
            return property is "Empty" or "IsEmpty";
        }

        // Every outcome and page of the socket client says whether the server answered, whether a screen asks it or not.
        if (property == "IsOk" && IsIn(space, "Nx.Socket")
            && (type.Name.EndsWith("Outcome", StringComparison.Ordinal) || type.Name.EndsWith("Page", StringComparison.Ordinal)))
        {
            return true;
        }

        // Audit columns of a stored row: the store fills them, whether a rule reads them or not.
        if (property is "CreatedAt" or "UpdatedAt" && IsIn(space, "Nx.Domain") && type.Name.EndsWith("Record", StringComparison.Ordinal))
        {
            return true;
        }

        // Tenant of the row (D9): a domain record says which organization it belongs to.
        return property == "OrganizationId"
            && IsIn(space, "Nx.Domain")
            && type.GetMethod("PrintMembers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) is not null;
    }

    private static bool IsIn(string space, string root) => space == root || space.StartsWith(root + ".", StringComparison.Ordinal);

    // A key is Type.Member, so a folder move leaves the list alone. Where two checked types have that name, the guard asks for the full name.
    public static readonly Dictionary<string, string> Properties = new(StringComparer.Ordinal)
    {
        ["OpenRoomResult.Created"] = "Result of the use case: the tests of the service tell creating a room from opening it by this.",
        ["BulkTagOutcome.Updated"] = "Number of conversations the bulk tag changed; the service tests read it. Follow-up.",
        ["OrganizationUnitMutationOutcome.MetadataVersion"] = "Version the store wrote; its tests read it. Follow-up.",
        ["RoomCaller.Id"] = "Part of the caller of a room use case; no rule reads it by name today. Follow-up.",
        ["ConnectionAuthThrottle.TrackedAccountCount"] = "Tests wait for or watch the throttle keeps its table bounded through it.",
        ["MessengerConnectorSupervisor.OutboundPump"] = "Tests wait for or watch the supervisor's outbound pump and its work through it.",
        ["ZaloRecallMarker.HistoryWaiting"] = "Tests wait for or watch a history recall marker is still waiting through it.",
        ["ZaloRecallMarker.LiveWaiting"] = "Tests wait for or watch a live recall marker is still waiting through it.",
        ["ZaloBackfillCoordinator.Current"] = "Tests wait for or watch the backfill pass to finish through it.",
        ["ZaloBackfillCoordinator.PendingDelay"] = "Tests wait for or watch the backfill to reach its wait through it.",
        ["ZaloConnectorSupervisor.OutboundPump"] = "Tests wait for or watch the supervisor's outbound pump and its work through it.",
        ["ZaloConnectorSupervisor.MarkerPump"] = "Tests wait for or watch the marker pump the supervisor runs through it.",
        ["FriendRequestRecord.SenderId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["FriendRequestRecord.Status"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["FriendRequestTransition.Allowed"] = "Verdict of a domain rule that the store double and the tests of the rule read; no production code reads it.",
        ["FriendRequestTransition.NewStatus"] = "Verdict of a domain rule that the store double and the tests of the rule read; no production code reads it.",
        ["FriendRequestTransition.Rejection"] = "Verdict of a domain rule that the store double and the tests of the rule read; no production code reads it.",
        ["RoomInvitationRecord.Status"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomInvitationTransition.Allowed"] = "Verdict of a domain rule that the store double and the tests of the rule read; no production code reads it.",
        ["RoomInvitationTransition.NewStatus"] = "Verdict of a domain rule that the store double and the tests of the rule read; no production code reads it.",
        ["RoomInvitationTransition.Rejection"] = "Verdict of a domain rule that the store double and the tests of the rule read; no production code reads it.",
        ["RoomMemberRecord.IsHidden"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomMemberRecord.IsPinned"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomMemberRecord.MentionCount"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomMemberRecord.PinnedAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomMemberSummaryRecord.JoinedAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomRecord.AllowNewMemberHistory"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomRecord.AvatarObjectId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomRecord.DisappearingSeconds"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["RoomRecord.HighlightAdminMessages"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["CompiledRole.Id"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["DeviceSessionRecord.RevokeReason"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["MemberRecord.LastSeenAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["PrivacyAckRecord.AcknowledgedAt"] = "Consent evidence (PDP Law 91/2025): the time a member acknowledged stays with the record.",
        ["RoleCatalogStamp.Count"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["RoleCatalogStamp.HighestRevision"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["AppendOutboundResult.JobId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["AppendOutboundResult.MessageId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["ApplyInboundResult.MessageId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["EgressProxyBinding.ProxyId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["EgressProxyBinding.Revision"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["EnqueueReactionResult.Created"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["EnqueueReactionResult.JobId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["InboundEventRecord.ProviderEventKey"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["OutboundDispatch.ChannelAccountId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["OutboundDispatch.MessageId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["OutboundFailureReasons.Codes"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["OutboundJobRecord.DueAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["OutboundJobRecord.ProviderMessageId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["OutboundJobRecord.Reaction"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["OutboundJobRecord.State"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["QuoteDispatch.ProviderThreadId"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["QueuedConversation.ChannelAccountId"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["QueuedConversation.WaitingSince"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["RoutingSettings.Version"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["PushRecoveryResult.Released"] = "Says what the store did or what was dispatched; the store tests read it.",
        ["StorageObjectRecord.CommittedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["RoomTimelineDispatch.ActiveRoomCount"] = "Tests wait for or watch idle rooms leaving the dispatcher through it.",
        ["AuthenticationJournal.Count"] = "Tests watch the journal staying bounded through it.",
        ["MemberKey.MemberId"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["MemberKey.OrganizationId"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["LocalizationService.PipelineColor0"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["LocalizationService.PipelineColor1"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["LocalizationService.PipelineColor2"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["LocalizationService.PipelineColor3"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["LocalizationService.PipelineColor4"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["LocalizationService.PipelineColor5"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["LocalizationService.PipelineColor6"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["LocalizationService.PipelineColor7"] = "Colour name of a pipeline: the code makes its key at run time from the place in the palette.",
        ["PermissionCheckedByServiceAttribute.Permissions"] = "Documents on a handler what its service checks; the parity test of the handlers reads it.",
        ["ResumeAdmissionGate.Admitted"] = "Tests wait for or watch the resume gate admitting through it.",
        ["ResumeAdmissionGate.Available"] = "Tests wait for or watch the free places of the resume gate through it.",
        ["ResumeAdmissionGate.Denied"] = "Tests wait for or watch the resume gate refusing through it.",
        ["ResumeAdmissionGate.PeakInFlight"] = "Tests wait for or watch the resume gate never passing its limit through it.",
        ["OrganizationDispatchQueue.ActiveOrganizations"] = "Tests wait for or watch idle organizations leaving the dispatch queue through it.",
        ["PostgresDataSourceOptions.Disabled"] = "Options of a host without a database, used by the host tests.",
        ["ReleasePackage.Channel"] = "Field of the release manifest, part of its format. Follow-up.",
        ["ReleasePackage.ReleaseNotesUrl"] = "Field of the release manifest, part of its format. Follow-up.",
        ["DesktopStartupRegistrationService.EntryPath"] = "Tests wait for or watch where the start-up entry is written through it.",
        ["SecretProtectorSelection.FallbackReason"] = "Why the platform store was not used; the protection tests read it. Follow-up.",
        ["SecretProtectorSelection.Scheme"] = "Which protection was chosen; the protection tests read it.",
        ["SecretProtectorSelection.StoreName"] = "Which store was chosen; the protection tests read it.",
        ["SessionVaultUnavailableException.IsPermanent"] = "Says whether a retry can help; the vault tests check the distinction.",
        ["SocketWorkspaceSession.ChannelCatchUp"] = "Tests wait for or watch the catch-up to finish through it.",
        ["SocketWorkspaceSession.CustomerPurge"] = "Tests wait for or watch the purge of hidden customers to finish through it.",
        ["SocketWorkspaceSession.HiddenHistory"] = "Tests wait for or watch the purge of hidden history to finish through it.",
        ["ISocketConnection.IsAuthenticated"] = "Tests wait for or watch the connection being signed in or not through it.",
        ["SocketSession.IsAuthenticated"] = "Tests wait for or watch the connection being signed in or not through it.",
        ["AuditEntrySnapshot.TargetId"] = "What an audit row names as acted on. No screen shows it yet, and audit data is not removed from the reply.",
        ["AuditEntrySnapshot.TargetKind"] = "What kind of thing an audit row acted on. No screen shows it yet, and audit data is not removed from the reply.",
        ["SignInWithPasswordOutcome.HomeNodeWebSocketUrl"] = "The node an organization lives on (one organization, one node). The server fills it from the organization; no client moves there yet.",
        ["CustomerBookEntry.AddedAtUnixMs"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["CustomerSnapshot.LastMessageAtUnixMs"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["CustomerTotalsOutcome.WithoutDeal"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["DealSnapshot.ChannelAccountId"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["DealSnapshot.ClosedByMemberId"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["DealSnapshot.OpenedAtUnixMs"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["DealSnapshot.OpenedByMemberId"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["FollowUpSnapshot.CreatedAtUnixMs"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["FollowUpSnapshot.CreatedByMemberId"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["FollowUpSnapshot.DoneByMemberId"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["UpsertDealStageOutcome.StageId"] = "Mapped from the server reply by the socket client; no screen reads it, its tests do.",
        ["ThumbnailCache.Count"] = "Tests watch the cache staying bounded through it.",
        ["MessageActionsBar.MenuPlacement"] = "XAML sets it; only the setter is used.",
        ["FriendRequestItem.PeerEmail"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["RoomBoardEntryItem.AuthorId"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["RoomInvitationItem.InviterMemberId"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["RoomInvitationItem.MemberCount"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["RoomInvitationItem.RoomId"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["LocalWorkspaceStore.CheckpointCount"] = "How many checkpoints the store ran; the store tests check when removed text leaves the disk by it.",
        ["ScopeKeyUnavailableException.IsPermanent"] = "Says whether a retry can help; the key store tests check the distinction.",
        ["ChooseServerViewModel.PinnedHostKey"] = "The pinned server (D2); tests check which host is pinned through it.",
        ["ChooseServerViewModel.TofuPromptHostKey"] = "The server being confirmed (D2); tests check the prompt through it.",
        ["ChooseServerViewModel.TofuPromptPublicKeyHex"] = "The key being confirmed (D2); tests check the prompt through it.",
        ["AppShellViewModel.ForgetDecodedPictures"] = "Set by the shell view; the view model calls the field behind it.",
        ["FriendsListViewModel.FriendsSearchSettled"] = "Tests wait for or watch the friend search to finish through it.",
        ["SidebarMessageSearchViewModel.Settled"] = "Tests wait for or watch the message search to finish through it.",
        ["CustomerInfoViewModel.BeginEditCustomerInfoCommand"] = "Generated for a method the workspace calls directly; tests use the command.",
        ["OmnichannelAssignmentViewModel.NamesResolved"] = "Tests wait for or watch the names of the assignees to arrive through it.",
        ["RoomStateCache.Time"] = "The workspace sets the clock; the getter pairs with KeptMessages.Time.",
        ["ServerOptions.ConfiguredHostKey"] = "The configured server; the options tests read it.",
        ["MembersScreen.Check"] = "The page writes it from the address; the screen filters on its own field.",
        ["AdministeredRoomMembersOutcome.Total"] = "Read by the numbered list of rooms in the portal (prompt 833, page R8).",
        ["AdministeredRoomsOutcome.Total"] = "Read by the numbered list of rooms in the portal (prompt 833, page R8).",
        ["AuditLogPage.Entries"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["AuditLogPage.HasMore"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["AuditLogPage.Status"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["Nx.Socket.Identity.Compliance.AuditLogPage.Total"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["PagedTotal.IsMore"] = "Read by the numbered lists of people (R3), customers (R6), rooms (R8) and the audit log (R9) of the portal (prompt 833).",
        ["PagedTotal.Total"] = "Read by the numbered lists of people (R3), customers (R6), rooms (R8) and the audit log (R9) of the portal (prompt 833).",
        ["Nx.Socket.Identity.StaffRecords.PeoplePage.Departments"] = "Read by the numbered list of people in the portal (prompt 833, page R3).",
        ["Nx.Socket.Identity.StaffRecords.PeoplePage.Total"] = "Read by the numbered list of people in the portal (prompt 833, page R3).",
        ["PersonRow.StartDate"] = "Read by the numbered list of people in the portal (prompt 833, page R3).",
    };

    public static readonly Dictionary<string, string> EnumMembers = new(StringComparer.Ordinal)
    {
        ["AnnouncementLevel.None"] = "Zero value of a wire enum; a packet without a level reads as this.",
        ["AnnouncementState.None"] = "Zero value of a wire enum; a packet without a state reads as this.",
        ["PushDevicePlatform.MacOs"] = "Sent as a number by a macOS client; the wire and the database hold it.",
        ["PushDeviceProvider.Wns"] = "Sent as a number by a Windows client; the wire and the database hold it.",
        ["ConversationState.Pending"] = "State of a conversation, which prompt 660 leaves alone.",
        ["ConversationState.Resolved"] = "State of a conversation, which prompt 660 leaves alone.",
        ["EgressProxyKind.Unspecified"] = "Zero value of a wire enum; a packet without a kind reads as this and is refused.",
        ["RoomInvitationStatus.Cancelled"] = "Value of a stored column that the database constraint allows; nothing cancels an invitation yet.",
        ["ContactPhoneSource.Agent"] = "Value of a stored column, written by SQL as a number.",
        ["ContactPhoneSource.Detected"] = "Value of a stored column, written by SQL as a number.",
        ["ContactPhoneSource.None"] = "Value of a stored column, written by SQL as a number.",
        ["OutboundJobKind.React"] = "Value of a stored column, written by SQL and read back as a number.",
        ["OutboundJobState.Pending"] = "Value of a stored column, written and matched by SQL as a number.",
        ["OutboundJobState.Sending"] = "Value of a stored column, written and matched by SQL as a number.",
        ["OutboundJobState.Sent"] = "Value of a stored column, written and matched by SQL as a number.",
        ["StorageObjectStatus.PendingDelete"] = "Value of a stored column, written and matched by SQL as a number.",
        ["StorageObjectStatus.Recalled"] = "Value of a stored column, written and matched by SQL as a number.",
        ["SecretScheme.None"] = "Zero value of the scheme byte in a stored secret; a file without a scheme reads as this.",
    };
}
