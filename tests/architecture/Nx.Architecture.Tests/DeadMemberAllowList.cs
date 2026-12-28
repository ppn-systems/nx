// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Architecture.Tests;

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

        // Tenant of the row (D9): a domain record says which organization it belongs to.
        return property == "OrganizationId"
            && (space == "Nx.Domain" || space.StartsWith("Nx.Domain.", StringComparison.Ordinal))
            && type.GetMethod("PrintMembers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) is not null;
    }

    public static readonly Dictionary<string, string> Properties = new(StringComparer.Ordinal)
    {
        ["Nx.Abstractions.Chat.OpenRoomResult.Created"] = "Result of the use case: the tests of the service tell creating a room from opening it by this.",
        ["Nx.Abstractions.Omnichannel.BulkTagOutcome.Updated"] = "Number of conversations the bulk tag changed; the service tests read it. Follow-up.",
        ["Nx.Abstractions.Persistence.OrganizationUnits.OrganizationUnitMutationOutcome.MetadataVersion"] = "Version the store wrote; its tests read it. Follow-up.",
        ["Nx.Application.Chat.RoomCaller.Id"] = "Part of the caller of a room use case; no rule reads it by name today. Follow-up.",
        ["Nx.Application.Identity.ConnectionAuthThrottle.TrackedAccountCount"] = "Tests wait for or watch the throttle keeps its table bounded through it.",
        ["Nx.Connector.Messenger.Runtime.MessengerConnectorSupervisor.Dispatcher"] = "Tests wait for or watch the supervisor's dispatcher and its work through it.",
        ["Nx.Connector.Zalo.Inbound.ZaloRecallMarker.HistoryWaiting"] = "Tests wait for or watch a history recall marker is still waiting through it.",
        ["Nx.Connector.Zalo.Inbound.ZaloRecallMarker.LiveWaiting"] = "Tests wait for or watch a live recall marker is still waiting through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloBackfillCoordinator.Current"] = "Tests wait for or watch the backfill pass to finish through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloBackfillCoordinator.PendingDelay"] = "Tests wait for or watch the backfill to reach its wait through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloConnectorSupervisor.Dispatcher"] = "Tests wait for or watch the supervisor's dispatcher and its work through it.",
        ["Nx.Connector.Zalo.Runtime.ZaloConnectorSupervisor.MarkerPump"] = "Tests wait for or watch the marker pump the supervisor runs through it.",
        ["Nx.Domain.Chat.FriendRequestRecord.SenderId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.FriendRequestRecord.Status"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.FriendRequestTransition.Allowed"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.FriendRequestTransition.NewStatus"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.FriendRequestTransition.Rejection"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.RoomInvitationRecord.Status"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomInvitationTransition.Allowed"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.RoomInvitationTransition.NewStatus"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.RoomInvitationTransition.Rejection"] = "Verdict of a domain rule; its tests check the rule through it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Chat.RoomMemberRecord.IsHidden"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomMemberRecord.IsPinned"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomMemberRecord.MentionCount"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomMemberRecord.PinnedAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomMemberSummaryRecord.JoinedAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomRecord.AllowNewMemberHistory"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomRecord.AvatarObjectId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomRecord.DisappearingSeconds"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Chat.RoomRecord.HighlightAdminMessages"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.CompiledRole.Id"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.DeviceSessionRecord.RevokeReason"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.MemberRecord.LastSeenAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Identity.PrivacyAckRecord.AcknowledgedAt"] = "Consent evidence (PDP Law 91/2025): the time a member acknowledged stays with the record.",
        ["Nx.Domain.Identity.RoleCatalogStamp.Count"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["Nx.Domain.Identity.RoleCatalogStamp.HighestRevision"] = "Part of a key: record equality compares it, no code reads it by name.",
        ["Nx.Domain.Omnichannel.AppendOutboundResult.JobId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.AppendOutboundResult.MessageId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.ApplyInboundResult.MessageId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.ChannelAccountRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.ConnectorCommandRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.ConversationRecord.CreatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.ConversationRecord.EscalationCount"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.ConversationRecord.UpdatedAt"] = "Audit column of the row, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.ConversationRecord.WaitingSince"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
        ["Nx.Domain.Omnichannel.EgressProxyBinding.ProxyId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.EgressProxyBinding.Revision"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.EnqueueActionResult.Created"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.EnqueueActionResult.JobId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.InboundEventRecord.ProviderEventKey"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.OutboundDispatch.ChannelAccountId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.OutboundDispatch.MessageId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.OutboundFailureReasons.Codes"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.OutboundJobRecord.DueAt"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.OutboundJobRecord.ProviderMessageId"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.OutboundJobRecord.Reaction"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.OutboundJobRecord.State"] = "Stored state of the row: the store fills it and the store doubles and tests of the store compare it.",
        ["Nx.Domain.Omnichannel.QuoteDispatch.ProviderThreadId"] = "Says what the store did or what was dispatched; the store tests read it. Not deleted by prompt 660; follow-up.",
        ["Nx.Domain.Omnichannel.Routing.EscalationCandidate.EscalationCount"] = "Setting of customer routing and state of a conversation, which prompt 660 leaves alone.",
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
        ["Nx.Install.Domain.BrandInstallProfile.ThemeColorHex"] = "Field of the brand profile file, part of its format. Follow-up.",
        ["Nx.Install.Domain.ReleasePackage.Channel"] = "Field of the release manifest, part of its format. Follow-up.",
        ["Nx.Install.Domain.ReleasePackage.ReleaseNotesUrl"] = "Field of the release manifest, part of its format. Follow-up.",
        ["Nx.Shell.Platform.DesktopStartupRegistrationService.EntryPath"] = "Tests wait for or watch where the start-up entry is written through it.",
        ["Nx.Shell.Platform.Protection.SecretProtectorSelection.FallbackReason"] = "Why the platform store was not used; the protection tests read it. Follow-up.",
        ["Nx.Shell.Platform.Protection.SecretProtectorSelection.Scheme"] = "Which protection was chosen; the protection tests read it.",
        ["Nx.Shell.Platform.Protection.SecretProtectorSelection.StoreName"] = "Which store was chosen; the protection tests read it.",
        ["Nx.Shell.Platform.SessionVaultUnavailableException.IsPermanent"] = "Says whether a retry can help; the vault tests check the distinction.",
        ["Nx.Shell.Services.Session.SocketWorkspaceSession.ChannelCatchUp"] = "Tests wait for or watch the catch-up to finish through it.",
        ["Nx.Shell.Services.Session.SocketWorkspaceSession.CustomerPurge"] = "Tests wait for or watch the purge of hidden customers to finish through it.",
        ["Nx.Shell.Services.Session.SocketWorkspaceSession.HiddenHistory"] = "Tests wait for or watch the purge of hidden history to finish through it.",
        ["Nx.Socket.Abstractions.ISocketConnection.IsAuthenticated"] = "Tests wait for or watch the connection being signed in or not through it.",
        ["Nx.Socket.Chat.AdministeredRoomMembersOutcome.RoomId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.ChatTimelinePush.Kind"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.ChatTimelinePush.RoomId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.ChatTimelinePush.RoomSeq"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.ContactsChangedPush.ChangeKind"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.OpenRoomOutcome.Kind"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.OverseeHistoryOutcome.RoomId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.OverseeRoomSnapshot.IsArchived"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.RoomHistoryOutcome.RoomId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.SendMessageOutcome.ClientMessageId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.SendMessageOutcome.RoomId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Chat.SyncRoomOutcome.RoomId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Connection.SocketSession.IsAuthenticated"] = "Tests wait for or watch the connection being signed in or not through it.",
        ["Nx.Socket.Identity.AuditEntrySnapshot.TargetId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Identity.AuditEntrySnapshot.TargetKind"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Identity.DataSubjectExportDownloadSnapshot.ExpiresAtUnixMs"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Identity.DataSubjectExportDownloadSnapshot.FileName"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Identity.OrganizationMemberSnapshot.AvatarObjectId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Identity.SignInWithPasswordOutcome.HomeNodeWebSocketUrl"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.ChannelContactSnapshot.AvatarObjectId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.ChannelContactSnapshot.UpdatedAtUnixMs"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.ChannelMessageSnapshot.QuotedMessageId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.ConversationHistoryOutcome.ConversationId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.GroupParticipantsOutcome.ConversationId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.QrLoginSnapshot.ChannelAccountId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.SyncConversationOutcome.ConversationId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Omnichannel.UpsertEgressProxyOutcome.ProxyId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Sessions.SessionPrincipal.DeviceSessionId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Sessions.SessionPrincipal.RoleSlugs"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Storage.ObjectDownloadTicketOutcome.ContentType"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Storage.ObjectDownloadTicketOutcome.ExpiresAtUnixMs"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Storage.ObjectDownloadTicketOutcome.ObjectId"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Storage.ObjectDownloadTicketOutcome.SizeBytes"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Storage.ObjectUploadTicketOutcome.ExpiresAtUnixMs"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.Socket.Storage.StorageHolderSnapshot.Id"] = "Carries a field of the reply to the caller of the socket client; no screen uses it yet. Not deleted by prompt 660; follow-up.",
        ["Nx.UI.Components.Media.ThumbnailCache.Count"] = "Tests watch the cache staying bounded through it.",
        ["Nx.UI.Components.Views.Timeline.MessageActionsBar.MenuPlacement"] = "XAML sets it; only the setter is used.",
        ["Nx.UI.Showcase.ShowcaseWorkspaceSession.AllowStrangerMessages"] = "Tests wait for or watch what the showcase was told through it.",
        ["Nx.UI.Showcase.ShowcaseWorkspaceSession.LastPasswordChangeRevokedOthers"] = "Tests wait for or watch what the showcase was told through it.",
        ["Nx.UI.Showcase.ShowcaseWorkspaceSession.MarkReadHistory"] = "Tests wait for or watch what the showcase was told through it.",
        ["Nx.UI.Showcase.ShowcaseWorkspaceSession.TypingHistory"] = "Tests wait for or watch what the showcase was told through it.",
        ["Nx.UI.Storage.LocalStore.LocalStoreSchemaTooNewException.DatabaseVersion"] = "Detail of the exception for whoever reports it; the store tests check it.",
        ["Nx.UI.Storage.LocalStore.LocalStoreSchemaTooNewException.SupportedVersion"] = "Detail of the exception for whoever reports it; the store tests check it.",
        ["Nx.UI.Storage.LocalStore.ScopeKeyUnavailableException.IsPermanent"] = "Says whether a retry can help; the key store tests check the distinction.",
        ["Nx.UI.ViewModels.Onboarding.ChooseServerViewModel.PinnedHostKey"] = "The pinned server (D2); tests check which host is pinned through it.",
        ["Nx.UI.ViewModels.Onboarding.ChooseServerViewModel.TofuPromptHostKey"] = "The server being confirmed (D2); tests check the prompt through it.",
        ["Nx.UI.ViewModels.Onboarding.ChooseServerViewModel.TofuPromptPublicKeyHex"] = "The key being confirmed (D2); tests check the prompt through it.",
        ["Nx.UI.ViewModels.Shell.AppShellViewModel.ForgetDecodedPictures"] = "Set by the shell view; the view model calls the field behind it.",
        ["Nx.UI.ViewModels.Workspace.Contacts.FriendsListViewModel.FriendsSearchSettled"] = "Tests wait for or watch the friend search to finish through it.",
        ["Nx.UI.ViewModels.Workspace.Conversations.SidebarMessageSearchViewModel.Settled"] = "Tests wait for or watch the message search to finish through it.",
        ["Nx.UI.ViewModels.Workspace.Omnichannel.CustomerInfoViewModel.BeginEditCustomerInfoCommand"] = "Generated for a method the workspace calls directly; tests use the command.",
        ["Nx.UI.ViewModels.Workspace.Omnichannel.OmnichannelAssignmentViewModel.NamesResolved"] = "Tests wait for or watch the names of the assignees to arrive through it.",
        ["Nx.UI.ViewModels.Workspace.RoomStateCache.Time"] = "The workspace sets the clock; the getter pairs with KeptMessages.Time.",
        ["Nx.Web.ViewModels.Configuration.ServerOptions.ConfiguredHostKey"] = "The configured server; the options tests read it.",
        ["Nx.Web.ViewModels.Screens.AvailabilityScreen.IsLoading"] = "Loading state of the screen; its page does not draw it yet, tests read it. Follow-up.",
        ["Nx.Web.ViewModels.Screens.MembersScreen.Check"] = "The page writes it from the address; the screen filters on its own field.",
        ["Nx.Web.ViewModels.Screens.OrganizationSettingsScreen.IsLoading"] = "Loading state of the screen; its page does not draw it yet, tests read it. Follow-up.",
        ["Nx.Web.ViewModels.Screens.OrganizationUnitRow.RoomId"] = "Room of the unit; no page links to it yet. Follow-up.",
        ["Nx.Web.ViewModels.Screens.ProxyDirectory.IsLoading"] = "Loading state of the list; its page does not draw it yet, tests read it. Follow-up.",
        ["Nx.Web.ViewModels.Screens.QuickRepliesScreen.Placeholders"] = "The placeholders a reply may hold; its tests read them. Follow-up.",
        ["Nx.Web.ViewModels.Screens.RoutingScreen.AvailableMembers"] = "Search results without the pool; tests of the member search read it. Follow-up: the page lists every result.",
        ["Nx.Web.ViewModels.Session.ServerTrust.WarnsAboutMissingKey"] = "Says the portal runs without a configured key (D12); its tests pin that rule. Follow-up: the start-up log warns, no page reads this.",
    };

    public static readonly Dictionary<string, string> EnumMembers = new(StringComparer.Ordinal)
    {
        ["Nx.Contracts.Chat.Contacts.ContactsChangeKind.SnapshotChanged"] = "Value of a wire enum; the server sends no such change yet and the client treats every kind as \"reload\".",
        ["Nx.Contracts.Identity.Announcements.AnnouncementLevel.None"] = "Zero value of a wire enum; a packet without a level reads as this.",
        ["Nx.Contracts.Identity.Announcements.AnnouncementState.None"] = "Zero value of a wire enum; a packet without a state reads as this.",
        ["Nx.Contracts.Identity.Push.PushDevicePlatform.MacOs"] = "Sent as a number by a macOS client; the wire and the database hold it.",
        ["Nx.Contracts.Identity.Push.PushDeviceProvider.Wns"] = "Sent as a number by a Windows client; the wire and the database hold it.",
        ["Nx.Contracts.Omnichannel.Conversations.ConversationState.Pending"] = "State of a conversation, which prompt 660 leaves alone.",
        ["Nx.Contracts.Omnichannel.Conversations.ConversationState.Resolved"] = "State of a conversation, which prompt 660 leaves alone.",
        ["Nx.Contracts.Omnichannel.Proxies.EgressProxyKind.Unspecified"] = "Zero value of a wire enum; a packet without a kind reads as this and is refused.",
        ["Nx.Contracts.Omnichannel.Routing.OffHoursPolicy.AssignAnyway"] = "Setting of customer routing, which prompt 660 leaves alone.",
        ["Nx.Domain.Chat.RoomInvitationStatus.Cancelled"] = "Value of a stored column that the database constraint allows; nothing cancels an invitation yet.",
        ["Nx.Domain.Omnichannel.Inbox.ContactPhoneSource.Agent"] = "Value of a stored column, written by SQL as a number.",
        ["Nx.Domain.Omnichannel.Inbox.ContactPhoneSource.Detected"] = "Value of a stored column, written by SQL as a number.",
        ["Nx.Domain.Omnichannel.Inbox.ContactPhoneSource.None"] = "Value of a stored column, written by SQL as a number.",
        ["Nx.Domain.Omnichannel.OutboundJobKind.React"] = "Value of a stored column, written by SQL and read back as a number.",
        ["Nx.Domain.Omnichannel.OutboundJobState.Pending"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Omnichannel.OutboundJobState.Sending"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Omnichannel.OutboundJobState.Sent"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Storage.StorageObjectStatus.PendingDelete"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Domain.Storage.StorageObjectStatus.Recalled"] = "Value of a stored column, written and matched by SQL as a number.",
        ["Nx.Socket.Sessions.Protection.SecretScheme.None"] = "Zero value of the scheme byte in a stored secret; a file without a scheme reads as this.",
    };
}
