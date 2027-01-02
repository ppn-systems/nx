// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Npgsql;
using Nx.Application.Omnichannel.Routing;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.FollowUps;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence.Storage;

namespace Nx.Host.Composition;

/// <summary>Holds every PostgreSQL-backed store the production host composes over one data source.</summary>
internal sealed record PostgresStores
{
    /// <summary>Gets the identity stores.</summary>
    public required PostgresIdentityStores Identity { get; init; }

    /// <summary>Gets the member directory.</summary>
    public required PostgresMemberDirectory Members { get; init; }

    /// <summary>Gets the chat stores.</summary>
    public required ChatStores Chat { get; init; }

    /// <summary>Gets the storage object store.</summary>
    public required PostgresStorageObjectStore StorageObjects { get; init; }

    /// <summary>Gets the deletion queue of storage objects.</summary>
    public required PostgresStorageObjectDeletionQueue StorageObjectDeletions { get; init; }

    /// <summary>Gets the list of organizations.</summary>
    public required PostgresOrganizationDirectory OrganizationDirectory { get; init; }

    /// <summary>Gets the storage sums and limit store.</summary>
    public required PostgresStorageUsageStore StorageUsage { get; init; }

    /// <summary>Gets the file library store.</summary>
    public required PostgresFileLibraryStore Library { get; init; }

    /// <summary>Deletion of files of chat messages.</summary>
    public required PostgresFileDeletionStore FileDeletion { get; init; }

    /// <summary>Gets the omnichannel stores.</summary>
    public required OmnichannelStores Omnichannel { get; init; }

    /// <summary>Gets the routing stores.</summary>
    public required RoutingStores Routing { get; init; }

    /// <summary>Gets the tag store.</summary>
    public required PostgresTagStore Tags { get; init; }

    /// <summary>Gets the deal store.</summary>
    public required PostgresDealStore Deals { get; init; }

    /// <summary>Gets the deal step store.</summary>
    public required PostgresDealStageStore DealStages { get; init; }

    public required PostgresDealPipelineStore DealPipelines { get; init; }

    /// <summary>Gets the quick-reply store.</summary>
    public required PostgresQuickReplyStore QuickReplies { get; init; }

    /// <summary>Gets the inbox store.</summary>
    public required PostgresInboxStore Inbox { get; init; }

    /// <summary>Gets the follow-up store.</summary>
    public required PostgresFollowUpStore FollowUps { get; init; }

    /// <summary>Gets the push delivery store.</summary>
    public required PostgresPushDeliveryStore Push { get; init; }

    /// <summary>Gets the store of accounts linked by access token.</summary>
    public required PostgresAccessTokenAccountStore AccessTokenAccounts { get; init; }

    /// <summary>Gets the organization-unit (class, campus, team) store.</summary>
    public required PostgresOrganizationUnitStore OrganizationUnits { get; init; }

    /// <summary>Gets the staff record store.</summary>
    public required PostgresStaffRecordStore StaffRecords { get; init; }

    /// <summary>Gets the store of the list of people.</summary>
    public required PostgresPeopleStore People { get; init; }

    /// <summary>Gets the staff reminder store.</summary>
    public required PostgresStaffReminderStore StaffReminders { get; init; }

    /// <summary>Gets the staff file store.</summary>
    public required PostgresStaffFileStore StaffFiles { get; init; }

    /// <summary>Gets the audience resolver.</summary>
    public required AudienceResolver Audience { get; init; }

    /// <summary>Creates every store over <paramref name="dataSource"/> in the production construction order.</summary>
    /// <param name="dataSource">The shared PostgreSQL data source.</param>
    /// <returns>The composed stores.</returns>
    internal static PostgresStores Create(NpgsqlDataSource dataSource)
    {
        PostgresIdentityStores identity = new(dataSource);
        ChatStores chat = ChatComposition.CreateStores(dataSource);
        PostgresStorageObjectStore storageObjects = new(dataSource);
        OmnichannelStores omnichannel = OmnichannelComposition.CreateStores(dataSource);
        RoutingStores routing = OmnichannelComposition.CreateRoutingStores(dataSource);
        PostgresTagStore tags = new(dataSource);
        PostgresQuickReplyStore quickReplies = new(dataSource);
        PostgresInboxStore inbox = new(dataSource);
        PostgresPushDeliveryStore push = new(dataSource);
        AudienceResolver audience = new(omnichannel.Conversations, routing.Settings);
        return new PostgresStores
        {
            Identity = identity,
            Members = identity.Members,
            Chat = chat,
            StorageObjects = storageObjects,
            StorageObjectDeletions = new PostgresStorageObjectDeletionQueue(dataSource),
            OrganizationDirectory = new PostgresOrganizationDirectory(dataSource),
            StorageUsage = new PostgresStorageUsageStore(dataSource),
            Library = new PostgresFileLibraryStore(dataSource),
            FileDeletion = new PostgresFileDeletionStore(dataSource),
            Omnichannel = omnichannel,
            Routing = routing,
            Tags = tags,
            Deals = new PostgresDealStore(dataSource),
            DealStages = new PostgresDealStageStore(dataSource),
            DealPipelines = new PostgresDealPipelineStore(dataSource),
            QuickReplies = quickReplies,
            Inbox = inbox,
            FollowUps = new PostgresFollowUpStore(dataSource),
            Push = push,
            AccessTokenAccounts = new PostgresAccessTokenAccountStore(dataSource),
            OrganizationUnits = new PostgresOrganizationUnitStore(dataSource),
            StaffRecords = new PostgresStaffRecordStore(dataSource),
            People = new PostgresPeopleStore(dataSource),
            StaffReminders = new PostgresStaffReminderStore(dataSource),
            StaffFiles = new PostgresStaffFileStore(dataSource),
            Audience = audience,
        };
    }
}
