// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Hosting;
using Nx.Handlers.Chat;
using Nx.Handlers.Identity;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Push;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Nx.Handlers.Storage;

namespace Nx.Host.Composition;

/// <summary>Maps every packet handler class for the composed areas in a fixed order.</summary>
internal static class HandlerRegistration
{
    /// <summary>Maps the handlers of every composed area onto <paramref name="builder"/>.</summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="registry">The connection registry.</param>
    /// <param name="services">The composed services; a null member skips that area.</param>
    /// <param name="realtimePublisher">The realtime publisher.</param>
    internal static void Register(
        INetworkApplicationBuilder builder,
        ConnectionRegistry registry,
        HostServices services,
        RealtimePublisher? realtimePublisher)
    {
        MapIdentity(builder, registry, services, realtimePublisher);
        MapAdministration(builder, registry, services);
        MapChat(builder, registry, services.Chat);
        MapStorage(builder, registry, services);
        MapOmnichannel(builder, registry, services);
    }

    private static void MapIdentity(INetworkApplicationBuilder builder, ConnectionRegistry registry, HostServices services, RealtimePublisher? realtimePublisher)
    {
        IdentityServices? identityServices = services.Identity;
        if (identityServices is not null && realtimePublisher is not null)
        {
            _ = builder.MapHandlers(() => new IdentityHandlers(identityServices.Sessions, registry, realtimePublisher, services.Chat?.RoomBinder));
            _ = builder.MapHandlers(() => new MemberAccountHandlers(identityServices.Members, registry, realtimePublisher, services.Chat?.RoomBinder));
        }

        if (services.PushDevices is { } pushDeviceService)
        {
            _ = builder.MapHandlers(() => new PushDeviceHandlers(pushDeviceService, registry));
        }

        if (identityServices is not null)
        {
            _ = builder.MapHandlers(() => new OrganizationRbacHandlers(identityServices.Rbac, registry));
        }
    }

    private static void MapAdministration(INetworkApplicationBuilder builder, ConnectionRegistry registry, HostServices services)
    {
        if (services.AuditLog is { } auditLogService)
        {
            _ = builder.MapHandlers(() => new AuditLogHandlers(auditLogService, registry));
        }

        if (services.PrivacyNotices is { } privacyNoticeService)
        {
            _ = builder.MapHandlers(() => new PrivacyNoticeHandlers(privacyNoticeService, registry));
        }

        if (services.LocalDataKeyShares is { } localDataKeyShareService)
        {
            _ = builder.MapHandlers(() => new LocalDataKeyShareHandlers(localDataKeyShareService, registry));
        }

        if (services.DataSubjects is { } dataSubjectService)
        {
            _ = builder.MapHandlers(() => new DataSubjectHandlers(dataSubjectService, registry));
        }

        if (services.OrganizationUnits is { } organizationUnitService)
        {
            _ = builder.MapHandlers(() => new OrganizationUnitHandlers(organizationUnitService, registry));
        }

        if (services.OrganizationSettings is { } organizationSettingsService)
        {
            _ = builder.MapHandlers(() => new OrganizationSettingsHandlers(organizationSettingsService, registry));
        }

        if (services.Announcements is { } announcementService)
        {
            _ = builder.MapHandlers(() => new AnnouncementHandlers(announcementService, registry));
        }

        if (services.StaffRecords is { } staffRecordService && services.People is { } peopleService
            && services.StaffReminders is { } staffReminderService)
        {
            _ = builder.MapHandlers(() => new StaffRecordHandlers(staffRecordService, peopleService, staffReminderService, registry));
        }

        if (services.StaffFiles is { } staffFileService)
        {
            _ = builder.MapHandlers(() => new StaffFileHandlers(staffFileService, registry));
        }

        if (services.MemberAdmin is { } memberAdminService)
        {
            _ = builder.MapHandlers(() => new MemberAdminHandlers(memberAdminService, registry));
        }
    }

    private static void MapChat(INetworkApplicationBuilder builder, ConnectionRegistry registry, ChatServices? chatServices)
    {
        if (chatServices is null)
        {
            return;
        }

        _ = builder.MapHandlers(() => new ChatHandlers(chatServices.Messaging, chatServices.Sync, registry));
        _ = builder.MapHandlers(() => new ChatRoomHandlers(chatServices.RoomCreation, chatServices.RoomMembership, registry));
        _ = builder.MapHandlers(() => new ChatLabelHandlers(chatServices.Labels, registry));
        _ = builder.MapHandlers(() => new ChatContactHandlers(chatServices.Contacts, registry));
        _ = builder.MapHandlers(() => new ChatModerationHandlers(chatServices.Moderation, registry));
        _ = builder.MapHandlers(() => new ChatRoomAdministrationHandlers(chatServices.Administration, registry));
        _ = builder.MapHandlers(() => new ChatPreferenceHandlers(chatServices.Preferences, registry));
        _ = builder.MapHandlers(() => new ChatBoardHandlers(chatServices.Board, registry));
        _ = builder.MapHandlers(() => new ChatMessageActionHandlers(chatServices.MessageActions, registry));
        _ = builder.MapHandlers(() => new ChatOverseeHandlers(chatServices.Oversee, registry));
        _ = builder.MapHandlers(() => new ChatPresenceHandlers(chatServices.Presence, registry));
        _ = builder.MapHandlers(() => new ChatReactionHandlers(chatServices.Reactions, registry));
        _ = builder.MapHandlers(() => new ChatPollHandlers(chatServices.Polls, registry));
    }

    private static void MapStorage(INetworkApplicationBuilder builder, ConnectionRegistry registry, HostServices services)
    {
        if (services.Storage is { } storageService)
        {
            _ = builder.MapHandlers(() => new StorageHandlers(storageService, registry));
        }

        if (services.StorageUsage is { } storageUsageService)
        {
            _ = builder.MapHandlers(() => new StorageUsageHandlers(storageUsageService, registry));
        }

        if (services.FileLibrary is { } fileLibraryService)
        {
            _ = builder.MapHandlers(() => new FileLibraryHandlers(fileLibraryService, registry));
        }

        if (services.FileDeletion is { } fileDeletionService)
        {
            _ = builder.MapHandlers(() => new FileDeletionHandlers(fileDeletionService, registry));
        }
    }

    private static void MapOmnichannel(INetworkApplicationBuilder builder, ConnectionRegistry registry, HostServices services)
    {
        if (services.Omnichannel is { } omnichannel)
        {
            _ = builder.MapHandlers(() => new OmnichannelAccountHandlers(omnichannel.Accounts, omnichannel.AccountManager, omnichannel.TokenAccounts, registry));
            _ = builder.MapHandlers(() => new OmnichannelConversationHandlers(omnichannel.Sync, omnichannel.Outbound, omnichannel.Assignment, omnichannel.Markers, omnichannel.MessageActions, registry));
            _ = builder.MapHandlers(() => new OmnichannelMessageActionHandlers(omnichannel.MessageActions, registry));
            _ = builder.MapHandlers(() => new OmnichannelGroupParticipantHandlers(omnichannel.Sync, registry));
            _ = builder.MapHandlers(() => new OmnichannelHistoryHandlers(omnichannel.History, registry));
        }

        if (services.CareReports is { } careReportService)
        {
            _ = builder.MapHandlers(() => new OmnichannelReportHandlers(careReportService, registry));
        }

        if (services.OmnichannelRouting is { } omniRoutingService)
        {
            _ = builder.MapHandlers(() => new OmnichannelRoutingHandlers(omniRoutingService, registry));
        }

        if (services.OmnichannelProxies is { } omniProxyService)
        {
            _ = builder.MapHandlers(() => new EgressProxyHandlers(omniProxyService, registry));
        }

        if (services.OmnichannelTags is { } omniTagService)
        {
            _ = builder.MapHandlers(() => new OmnichannelTagHandlers(omniTagService, registry));
        }

        if (services is { OmnichannelDeals: { } omniDealService, OmnichannelDealPipelines: { } omniDealPipelineService })
        {
            _ = builder.MapHandlers(() => new OmnichannelDealHandlers(omniDealService, omniDealPipelineService, registry));
        }

        if (services.OmnichannelQuickReplies is { } omniQuickReplyService)
        {
            _ = builder.MapHandlers(() => new OmnichannelQuickReplyHandlers(omniQuickReplyService, registry));
        }

        if (services.OmnichannelContacts is { } contactService)
        {
            _ = builder.MapHandlers(() => new OmnichannelContactHandlers(contactService, registry));
        }

        if (services.OmnichannelFollowUps is { } followUpService)
        {
            _ = builder.MapHandlers(() => new OmnichannelFollowUpHandlers(followUpService, registry));
        }

        if (services.CustomerList is { } customerListService)
        {
            _ = builder.MapHandlers(() => new OmnichannelCustomerHandlers(customerListService, registry));
        }

        if (services.CustomerBook is { } customerBookService)
        {
            _ = builder.MapHandlers(() => new OmnichannelCustomerBookHandlers(customerBookService, registry));
        }

        if (services.InboxFilters is { } inboxFilterService)
        {
            _ = builder.MapHandlers(() => new OmnichannelInboxFilterHandlers(inboxFilterService, registry));
        }

        if (services.OmnichannelPolls is { } pollService && services.OmnichannelPollActions is { } pollActionService)
        {
            _ = builder.MapHandlers(() => new OmnichannelPollHandlers(pollService, pollActionService, registry));
        }

        if (services.OmnichannelFriendRequests is { } friendService)
        {
            _ = builder.MapHandlers(() => new OmnichannelFriendRequestHandlers(friendService, registry));
        }

        if (services.OmnichannelFriendInvites is { } inviteService)
        {
            _ = builder.MapHandlers(() => new OmnichannelFriendInviteHandlers(inviteService, registry));
        }
    }
}
