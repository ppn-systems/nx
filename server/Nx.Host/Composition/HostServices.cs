// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Identity;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Identity.People;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Abstractions.Omnichannel.Inbox;
using Nx.Abstractions.Omnichannel.Polls;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Push;
using Nx.Abstractions.Storage;

namespace Nx.Host.Composition;

/// <summary>Bundles the optional services the host maps packet handlers for; a null member means that area is not composed.</summary>
internal sealed record HostServices
{
    /// <summary>Gets the identity services.</summary>
    public IdentityServices? Identity { get; init; }

    /// <summary>Gets the chat services.</summary>
    public ChatServices? Chat { get; init; }

    /// <summary>Gets the storage service.</summary>
    public IStorageService? Storage { get; init; }

    /// <summary>Gets the storage use and limit service.</summary>
    public IStorageUsageService? StorageUsage { get; init; }

    /// <summary>Gets the file library.</summary>
    public IFileLibraryService? FileLibrary { get; init; }

    /// <summary>Deletion of files of chat messages.</summary>
    public IFileDeletionService? FileDeletion { get; init; }

    /// <summary>Gets the omnichannel account and conversation services.</summary>
    public OmnichannelServices? Omnichannel { get; init; }

    /// <summary>Gets the customer-care figures service.</summary>
    public ICareReportService? CareReports { get; init; }

    /// <summary>Gets the service of the list of customers in care.</summary>
    public ICustomerListService? CustomerList { get; init; }

    /// <summary>Gets the service of the book of all customers.</summary>
    public ICustomerBookService? CustomerBook { get; init; }

    public IInboxFilterService? InboxFilters { get; init; }

    /// <summary>Gets the omnichannel routing service.</summary>
    public IRoutingService? OmnichannelRouting { get; init; }

    /// <summary>Gets the omnichannel tag service.</summary>
    public ITagService? OmnichannelTags { get; init; }

    /// <summary>Gets the omnichannel deal service.</summary>
    public IDealService? OmnichannelDeals { get; init; }

    /// <summary>Gets the service of pipelines and their steps.</summary>
    public IDealPipelineService? OmnichannelDealPipelines { get; init; }

    /// <summary>Gets the omnichannel quick-reply service.</summary>
    public IQuickReplyService? OmnichannelQuickReplies { get; init; }

    /// <summary>Gets the omnichannel contact service.</summary>
    public IContactService? OmnichannelContacts { get; init; }

    /// <summary>Gets the follow-up service.</summary>
    public IFollowUpService? OmnichannelFollowUps { get; init; }

    /// <summary>Gets the manual friend lookup and friend request service.</summary>
    public IChannelFriendRequestService? OmnichannelFriendRequests { get; init; }

    /// <summary>Gets the service that answers received friend requests.</summary>
    public IChannelFriendInviteService? OmnichannelFriendInvites { get; init; }

    /// <summary>Gets the channel poll service, when omnichannel is configured.</summary>
    public IChannelPollService? OmnichannelPolls { get; init; }

    /// <summary>Gets the channel poll action service, when omnichannel is configured.</summary>
    public IChannelPollActionService? OmnichannelPollActions { get; init; }

    /// <summary>Gets the egress proxy service.</summary>
    public IEgressProxyService? OmnichannelProxies { get; init; }

    /// <summary>Gets the push device service.</summary>
    public IPushDeviceService? PushDevices { get; init; }

    /// <summary>Gets the audit log service.</summary>
    public IAuditLogService? AuditLog { get; init; }

    /// <summary>Gets the member administration service.</summary>
    public IMemberAdminService? MemberAdmin { get; init; }

    /// <summary>Gets the staff record service.</summary>
    public IStaffRecordService? StaffRecords { get; init; }

    /// <summary>Gets the service of the list of people.</summary>
    public IPeopleService? People { get; init; }

    /// <summary>Gets the staff reminder service.</summary>
    public IStaffReminderService? StaffReminders { get; init; }

    public IStaffFileService? StaffFiles { get; init; }

    /// <summary>Gets the privacy notice service.</summary>
    public IPrivacyNoticeService? PrivacyNotices { get; init; }

    /// <summary>Gets the local data key share service.</summary>
    public ILocalDataKeyShareService? LocalDataKeyShares { get; init; }

    /// <summary>Gets the data-subject service.</summary>
    public IDataSubjectService? DataSubjects { get; init; }

    /// <summary>Gets the organization-unit service.</summary>
    public IOrganizationUnitService? OrganizationUnits { get; init; }

    /// <summary>Gets the organization settings service.</summary>
    public IOrganizationSettingsService? OrganizationSettings { get; init; }

    /// <summary>Gets the announcement service.</summary>
    public IAnnouncementService? Announcements { get; init; }
}
