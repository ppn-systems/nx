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

        // Keys made at run time, so that no code names the property the build writes for them: the colour names of the
        // pipelines, by their place in the palette.
        if (type.FullName == "Nx.UI.Core.Localization.LocalizationService")
        {
            return property.StartsWith("PipelineColor", StringComparison.Ordinal);
        }

        // Every typed identifier has the same shape.
        if (space == "Nx.Domain.Identifiers")
        {
            return property is "Empty" or "IsEmpty";
        }

        // Tenant of the row (D9): a domain record says which organization it belongs to.
        return property == "OrganizationId"
            && (space == "Nx.Domain" || space.StartsWith("Nx.Domain.", StringComparison.Ordinal))
            && type.GetMethod("PrintMembers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) is not null;
    }

    public static readonly Dictionary<string, string> Properties = new(StringComparer.Ordinal)
    {
        ["Nx.Abstractions.Chat.Rooms.OpenRoomResult.Created"] = "Result of the use case: the tests of the service tell creating a room from opening it by this.",
        ["Nx.Abstractions.Omnichannel.BulkTagOutcome.Updated"] = "Number of conversations the bulk tag changed; the service tests read it. Follow-up.",
        ["Nx.Abstractions.Persistence.OrganizationUnits.OrganizationUnitMutationOutcome.MetadataVersion"] = "Version the store wrote; its tests read it. Follow-up.",
        ["Nx.Application.Chat.RoomCaller.Id"] = "Part of the caller of a room use case; no rule reads it by name today. Follow-up.",
        ["Nx.Application.Identity.Sessions.ConnectionAuthThrottle.TrackedAccountCount"] = "Tests wait for or watch the throttle keeps its table bounded through it.",
        ["Nx.Connector.Messenger.Runtime.MessengerConnectorSupervisor.OutboundPump"] = "Tests wait for or watch the supervisor's outbound pump and its work through it.",
        ["Nx.Connector.Zalo.Inbound.ZaloRecallMarker.HistoryWaiting"] = "Tests wait for or watch a history recall marker is still waiting through it.",
        ["Nx.Connector.Zalo.Inbound.ZaloRecallMarker.LiveWaiting"] = "Tests wait for or watch a live recall marker is still waiting through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloBackfillCoordinator.Current"] = "Tests wait for or watch the backfill pass to finish through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloBackfillCoordinator.PendingDelay"] = "Tests wait for or watch the backfill to reach its wait through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloConnectorSupervisor.OutboundPump"] = "Tests wait for or watch the supervisor's outbound pump and its work through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloConnectorSupervisor.MarkerPump"] = "Tests wait for or watch the marker pump the supervisor runs through it.",
        ["Nx.Domain.Chat.Contacts.FriendRequestRecord.SenderId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Contacts.FriendRequestRecord.Status"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Contacts.FriendRequestTransition.Allowed"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.Contacts.FriendRequestTransition.NewStatus"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.Contacts.FriendRequestTransition.Rejection"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.Rooms.RoomInvitationRecord.Status"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomInvitationTransition.Allowed"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.Rooms.RoomInvitationTransition.NewStatus"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.Rooms.RoomInvitationTransition.Rejection"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.Rooms.RoomMemberRecord.IsHidden"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomMemberRecord.IsPinned"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomMemberRecord.MentionCount"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomMemberRecord.PinnedAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomMemberSummaryRecord.JoinedAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomRecord.AllowNewMemberHistory"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomRecord.AvatarObjectId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomRecord.DisappearingSeconds"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.Rooms.RoomRecord.HighlightAdminMessages"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.Roles.CompiledRole.Id"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.Sessions.DeviceSessionRecord.RevokeReason"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.Members.MemberRecord.LastSeenAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.DataSubjects.PrivacyAckRecord.AcknowledgedAt"] = "Consent evidence (PDP Law 91/2025): the time a member acknowledged stays with the record.",
        ["Nx.Domain.Identity.Roles.RoleCatalogStamp.Count"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["Nx.Domain.Identity.Roles.RoleCatalogStamp.HighestRevision"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["Nx.Domain.Omnichannel.Messaging.AppendOutboundResult.JobId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Messaging.AppendOutboundResult.MessageId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Inbound.ApplyInboundResult.MessageId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Accounts.ChannelAccountRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Accounts.ConnectorCommandRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Conversations.ConversationRecord.CreatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Conversations.ConversationRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Accounts.EgressProxyBinding.ProxyId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Accounts.EgressProxyBinding.Revision"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Messaging.EnqueueReactionResult.Created"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Messaging.EnqueueReactionResult.JobId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Inbound.InboundEventRecord.ProviderEventKey"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundDispatch.ChannelAccountId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundDispatch.MessageId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundFailureReasons.Codes"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobRecord.DueAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobRecord.ProviderMessageId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobRecord.Reaction"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobRecord.State"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.Messaging.QuoteDispatch.ProviderThreadId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Routing.QueuedConversation.ChannelAccountId"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Routing.QueuedConversation.WaitingSince"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Routing.RoutingSettings.Version"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Tags.TagRecord.CreatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.Tags.TagRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Push.PushDeviceRecord.CreatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Push.PushDeviceRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Push.PushRecoveryResult.Released"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Storage.StorageObjectRecord.CommittedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Handlers.Realtime.RoomTimelineDispatch.ActiveRoomCount"] = "Tests wait for or watch idle rooms leaving the dispatcher through it.",
        ["Nx.Handlers.Session.AuthenticationJournal.Count"] = "Tests watch the journal staying bounded through it.",
        ["Nx.Handlers.Session.ConnectionRegistry.MemberKey.MemberId"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["Nx.Handlers.Session.ConnectionRegistry.MemberKey.OrganizationId"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["Nx.Handlers.Session.ResumeAdmissionGate.Admitted"] = "Tests wait for or watch the resume gate admitting through it.",
        ["Nx.Handlers.Session.ResumeAdmissionGate.Available"] = "Tests wait for or watch the free places of the resume gate through it.",
        ["Nx.Handlers.Session.ResumeAdmissionGate.Denied"] = "Tests wait for or watch the resume gate refusing through it.",
        ["Nx.Handlers.Session.ResumeAdmissionGate.PeakInFlight"] = "Tests wait for or watch the resume gate never passing its limit through it.",
        ["Nx.Host.Omnichannel.OrganizationDispatchQueue.ActiveOrganizations"] = "Tests wait for or watch idle organizations leaving the dispatch queue through it.",
        ["Nx.Infrastructure.Persistence.PostgresDataSourceOptions.Disabled"] = "Options of a host without a database, used by the host tests.",
        ["Nx.Install.Domain.ReleasePackage.Channel"] = "Field of the release manifest, part of its format. Follow-up.",
        ["Nx.Install.Domain.ReleasePackage.ReleaseNotesUrl"] = "Field of the release manifest, part of its format. Follow-up.",
        ["Nx.Shell.Platform.Desktop.DesktopStartupRegistrationService.EntryPath"] = "Tests wait for or watch where the start-up entry is written through it.",
        ["Nx.Shell.Platform.Protection.SecretProtectorSelection.FallbackReason"] = "Why the platform store was not used; the protection tests read it. Follow-up.",
        ["Nx.Shell.Platform.Protection.SecretProtectorSelection.Scheme"] = "Which protection was chosen; the protection tests read it.",
        ["Nx.Shell.Platform.Protection.SecretProtectorSelection.StoreName"] = "Which store was chosen; the protection tests read it.",
        ["Nx.Shell.Platform.Vault.SessionVaultUnavailableException.IsPermanent"] = "Says whether a retry can help; the vault tests check the distinction.",
        ["Nx.Shell.Services.Session.SocketWorkspaceSession.ChannelCatchUp"] = "Tests wait for or watch the catch-up to finish through it.",
        ["Nx.Shell.Services.Session.SocketWorkspaceSession.CustomerPurge"] = "Tests wait for or watch the purge of hidden customers to finish through it.",
        ["Nx.Shell.Services.Session.SocketWorkspaceSession.HiddenHistory"] = "Tests wait for or watch the purge of hidden history to finish through it.",
        ["Nx.Socket.Connection.Abstractions.ISocketConnection.IsAuthenticated"] = "Tests wait for or watch the connection being signed in or not through it.",
        ["Nx.Socket.Connection.SocketSession.IsAuthenticated"] = "Tests wait for or watch the connection being signed in or not through it.",
        ["Nx.Socket.Identity.Compliance.AuditEntrySnapshot.TargetId"] = "What an audit row names as acted on. No screen shows it yet, and audit data is not removed from the reply.",
        ["Nx.Socket.Identity.Compliance.AuditEntrySnapshot.TargetKind"] = "What kind of thing an audit row acted on. No screen shows it yet, and audit data is not removed from the reply.",
        ["Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome.HomeNodeWebSocketUrl"] = "The node an organization lives on (one organization, one node). The server fills it from the organization; no client moves there yet.",
        ["Nx.Socket.Omnichannel.Customers.ClosedDealListOutcome.IsOk"] = "Pipelines on the socket client, used by the app or the portal in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.ContactDealsOutcome.IsOk"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.CustomerBookEntry.AddedAtUnixMs"] = "The book of all customers on the socket client, used by the screens of prompts after 703; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.CustomerBookOutcome.IsOk"] = "The book of all customers on the socket client, used by the screens of prompts after 703; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.CustomerCreateOutcome.IsOk"] = "The book of all customers on the socket client, used by the screens of prompts after 703; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.CustomerDetailsOutcome.IsOk"] = "The book of all customers on the socket client, used by the screens of prompts after 703; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.CustomerListOutcome.IsOk"] = "The list of customers in care on the socket client, used by the screen a later prompt writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.CustomerSnapshot.LastMessageAtUnixMs"] = "The list of customers in care on the socket client, used by the screen a later prompt writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.CustomerTotalsOutcome.IsOk"] = "The list of customers in care on the socket client, used by the screen a later prompt writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.CustomerTotalsOutcome.WithoutDeal"] = "Pipelines on the socket client, used by the app or the portal in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.DealSnapshot.ChannelAccountId"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.DealSnapshot.ClosedByMemberId"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.DealSnapshot.OpenedAtUnixMs"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.DealSnapshot.OpenedByMemberId"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.DealWriteOutcome.IsOk"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.FollowUpSnapshot.CreatedAtUnixMs"] = "What the follow-up socket client gives the screens, which a later prompt writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.FollowUpSnapshot.CreatedByMemberId"] = "What the follow-up socket client gives the screens, which a later prompt writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.FollowUpSnapshot.DoneByMemberId"] = "What the follow-up socket client gives the screens, which a later prompt writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.GetFollowUpsOutcome.IsOk"] = "What the follow-up socket client gives the screens, which a later prompt writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Conversations.InboxCountsOutcome.IsOk"] = "The filtered inbox on the socket client, used by the filter bar a later prompt than 697 writes; its tests read it.",
        ["Nx.Socket.Omnichannel.Customers.ListDealPipelinesOutcome.IsOk"] = "Pipelines on the socket client, used by the app or the portal in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.UpsertDealPipelineOutcome.IsOk"] = "Pipelines on the socket client, used by the app or the portal in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.UpsertDealStageOutcome.IsOk"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.Socket.Omnichannel.Customers.UpsertDealStageOutcome.StageId"] = "Deals on the socket client, used by the app in a later prompt.",
        ["Nx.UI.Components.Media.ThumbnailCache.Count"] = "Tests watch the cache staying bounded through it.",
        ["Nx.UI.Components.Views.Timeline.Rows.MessageActionsBar.MenuPlacement"] = "XAML sets it; only the setter is used.",
        ["Nx.UI.Core.Contacts.FriendRequestItem.PeerEmail"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["Nx.UI.Core.Rooms.RoomBoardEntryItem.AuthorId"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["Nx.UI.Core.Rooms.RoomInvitationItem.InviterMemberId"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["Nx.UI.Core.Rooms.RoomInvitationItem.MemberCount"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["Nx.UI.Core.Rooms.RoomInvitationItem.RoomId"] = "Mapped from the server snapshot with the row; no screen reads it yet.",
        ["Nx.UI.Storage.LocalStore.DiskLocalWorkspaceStore.CheckpointCount"] = "How many checkpoints the store ran; the store tests check when removed text leaves the disk by it.",
        ["Nx.UI.Storage.LocalStore.ScopeKeys.ScopeKeyUnavailableException.IsPermanent"] = "Says whether a retry can help; the key store tests check the distinction.",
        ["Nx.UI.ViewModels.Onboarding.ChooseServerViewModel.PinnedHostKey"] = "The pinned server (D2); tests check which host is pinned through it.",
        ["Nx.UI.ViewModels.Onboarding.ChooseServerViewModel.TofuPromptHostKey"] = "The server being confirmed (D2); tests check the prompt through it.",
        ["Nx.UI.ViewModels.Onboarding.ChooseServerViewModel.TofuPromptPublicKeyHex"] = "The key being confirmed (D2); tests check the prompt through it.",
        ["Nx.UI.ViewModels.Shell.AppShellViewModel.ForgetDecodedPictures"] = "Set by the shell view; the view model calls the field behind it.",
        ["Nx.UI.ViewModels.Workspace.Contacts.FriendsListViewModel.FriendsSearchSettled"] = "Tests wait for or watch the friend search to finish through it.",
        ["Nx.UI.ViewModels.Workspace.Conversations.SidebarMessageSearchViewModel.Settled"] = "Tests wait for or watch the message search to finish through it.",
        ["Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare.CustomerInfoViewModel.BeginEditCustomerInfoCommand"] = "Generated for a method the workspace calls directly; tests use the command.",
        ["Nx.UI.ViewModels.Workspace.Omnichannel.Assignment.OmnichannelAssignmentViewModel.NamesResolved"] = "Tests wait for or watch the names of the assignees to arrive through it.",
        ["Nx.UI.ViewModels.Workspace.State.RoomStateCache.Time"] = "The workspace sets the clock; the getter pairs with KeptMessages.Time.",
        ["Nx.Web.ViewModels.Configuration.ServerOptions.ConfiguredHostKey"] = "The configured server; the options tests read it.",
        ["Nx.Web.ViewModels.Screens.People.MembersScreen.Check"] = "The page writes it from the address; the screen filters on its own field.",
        ["Nx.Socket.Chat.Administration.AdministeredRoomMembersOutcome.Total"] = "Read by the numbered list of rooms in the portal (prompt 833, page R8).",
        ["Nx.Socket.Chat.Administration.AdministeredRoomsOutcome.Total"] = "Read by the numbered list of rooms in the portal (prompt 833, page R8).",
        ["Nx.Socket.Identity.Compliance.AuditLogPage.Entries"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["Nx.Socket.Identity.Compliance.AuditLogPage.HasMore"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["Nx.Socket.Identity.Compliance.AuditLogPage.Status"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["Nx.Socket.Identity.Compliance.AuditLogPage.Total"] = "Read by the audit log page of the portal (prompt 833, page R9).",
        ["Nx.Socket.Identity.PagedTotal.IsMore"] = "Read by the numbered lists of people (R3), customers (R6), rooms (R8) and the audit log (R9) of the portal (prompt 833).",
        ["Nx.Socket.Identity.PagedTotal.Total"] = "Read by the numbered lists of people (R3), customers (R6), rooms (R8) and the audit log (R9) of the portal (prompt 833).",
        ["Nx.Socket.Identity.StaffRecords.PeoplePage.Departments"] = "Read by the numbered list of people in the portal (prompt 833, page R3).",
        ["Nx.Socket.Identity.StaffRecords.PeoplePage.Total"] = "Read by the numbered list of people in the portal (prompt 833, page R3).",
        ["Nx.Socket.Identity.StaffRecords.PersonRow.StartDate"] = "Read by the numbered list of people in the portal (prompt 833, page R3).",
    };

    public static readonly Dictionary<string, string> EnumMembers = new(StringComparer.Ordinal)
    {
        ["Nx.Contracts.Identity.Announcements.AnnouncementLevel.None"] = "Zero value of a wire enum; a packet without a level reads as this.",
        ["Nx.Contracts.Identity.Announcements.AnnouncementState.None"] = "Zero value of a wire enum; a packet without a state reads as this.",
        ["Nx.Contracts.Identity.Push.PushDevicePlatform.MacOs"] = "Sent as a number by a macOS client; the wire and the database hold it.",
        ["Nx.Contracts.Identity.Push.PushDeviceProvider.Wns"] = "Sent as a number by a Windows client; the wire and the database hold it.",
        ["Nx.Contracts.Omnichannel.Conversations.ConversationState.Pending"] = "State of a conversation, which prompt 660 leaves alone.",
        ["Nx.Contracts.Omnichannel.Conversations.ConversationState.Resolved"] = "State of a conversation, which prompt 660 leaves alone.",
        ["Nx.Contracts.Omnichannel.Proxies.EgressProxyKind.Unspecified"] = "Zero value of a wire enum; a packet without a kind reads as this and is refused.",
        ["Nx.Domain.Chat.Rooms.RoomInvitationStatus.Cancelled"] = "Value of a stored column that the database constraint allows; nothing cancels an invitation yet.",
        ["Nx.Domain.Omnichannel.Inbox.ContactPhoneSource.Agent"] = "Value of a stored column, written by SQL as a number.",
        ["Nx.Domain.Omnichannel.Inbox.ContactPhoneSource.Detected"] = "Value of a stored column, written by SQL as a number.",
        ["Nx.Domain.Omnichannel.Inbox.ContactPhoneSource.None"] = "Value of a stored column, written by SQL as a number.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobKind.React"] = "Value of a stored column, written by SQL and read back as a number.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobState.Pending"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobState.Sending"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Omnichannel.Messaging.OutboundJobState.Sent"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Storage.StorageObjectStatus.PendingDelete"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Storage.StorageObjectStatus.Recalled"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Socket.Sessions.Protection.SecretScheme.None"] = "Zero value of the scheme byte in a stored secret; a file without a scheme reads as this.",
    };
}
