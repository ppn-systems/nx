// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Sessions;
using Nx.Application.Omnichannel.Inbox;
using Nx.Application.Storage;
using Nx.Application.Identity;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Customers;
using Nx.Application.Omnichannel.Reports;
using Nx.Application.Push;
using Nx.Domain.Identity.DataSubjects;
using Nx.Host.Configuration;
using Nx.Host.Internal;
using Nx.Handlers.Session;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Customers;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;

namespace Nx.Host.Composition;

/// <summary>Runs the PostgreSQL-backed host: guard, migrate, compose, bootstrap, build, start workers, run, stop.</summary>
internal static class PostgresHost
{
    /// <summary>Runs the PostgreSQL-backed host until <paramref name="cts"/> is cancelled.</summary>
    /// <param name="options">The host options.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="logger">The host logger.</param>
    /// <param name="cts">The source whose token stops the host and workers.</param>
    internal static async Task RunAsync(HostOptions options, ILoggerFactory loggerFactory, ILogger logger, CancellationTokenSource cts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.PostgresConnectionString);
        NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(options.PostgresConnectionString, options.PostgresDataSource);
        await using (dataSource.ConfigureAwait(false))
        {
            PostgresRuntimeRoleGuard.RuntimeRoleStatus roleStatus =
                await PostgresRuntimeRoleGuard.InspectAsync(dataSource, cts.Token).ConfigureAwait(false);
            if (roleStatus.IsPrivileged)
            {
                if (!PostgresRuntimeRoleGuard.IsDevelopment(options.EnvironmentName))
                {
                    logger.PrivilegedRoleRefused(roleStatus.RoleName, roleStatus.IsSuperuser, roleStatus.BypassesRowLevelSecurity);
                    Environment.ExitCode = 78;
                    return;
                }

                logger.PrivilegedRoleAllowedInDevelopment(roleStatus.RoleName, roleStatus.IsSuperuser, roleStatus.BypassesRowLevelSecurity);
            }

            if (options.AutoMigrate)
            {
                try
                {
                    await SqlMigrationRunner.MigrateAsync(dataSource, cts.Token).ConfigureAwait(false);
                }
                catch (MigrationFailedException ex)
                {
                    // The same lines as the migrate-only job, instead of an unhandled exception.
                    Program.LogMigrationFailure(logger, ex);
                    Environment.ExitCode = 1;
                    return;
                }
            }

            PostgresStores stores = PostgresStores.Create(dataSource);
            RoutingServiceSlot routingSlot = new();
            IAnnouncementService? announcements = null;
            OpenSessionSlot openSessions = new();
            OmnichannelNotifiers? omnichannelNotifiers = null;
            IPageTokenProtector? pageTokenProtector = OmnichannelComposition.CreatePageTokenProtector(options.PageTokenKey, logger);
            // Zeroes the Page-token working key after the runtime and workers have stopped.
            using IDisposable? pageTokenProtectorScope = pageTokenProtector as IDisposable;
            IProxyCredentialProtector? proxyProtector = OmnichannelComposition.CreateProxyCredentialProtector(options.ChannelProxyKey, logger);
            using IDisposable? proxyProtectorScope = proxyProtector as IDisposable;
            IStaffValueProtector? staffProtector = IdentityComposition.CreateStaffValueProtector(
                options.StaffRecordKey,
                [options.PageTokenKey, options.ChannelProxyKey],
                logger);
            using IDisposable? staffProtectorScope = staffProtector as IDisposable;
            string serverCountry = OmnichannelComposition.ResolveServerCountry(options.ServerCountry, logger);
            using System.Net.Http.HttpClient sidecarHttp = new();
            StorageServices storage = StorageComposition.Create(options, stores, sidecarHttp, logger);
            DataSubjectSettings dataSubjectSettings = options.DataSubjects.ToSettings();
            ConnectionAuthThrottle authThrottle = new();

            await IdentityComposition.BootstrapAsync(options, stores, logger, cts.Token).ConfigureAwait(false);

            HostRuntime runtime = Startup.BuildHost(
                options,
                logger,
                realtime => IdentityComposition.CreateIdentityServices(stores, authThrottle, realtime, loggerFactory, openSessions),
                chatFactory: (realtime, presence) => ChatComposition.CreateChatServices(
                    stores.Chat,
                    stores.Members,
                    realtime,
                    TimeProvider.System,
                    loggerFactory.CreateLogger("Nx.Application.Chat"),
                    stores.StorageObjects,
                    presence),
                storageService: storage.Service,
                storageUsageService: storage.Usage,
                fileLibraryService: storage.Library,
                fileDeletionFactory: (realtime, notifiers, permissions) => new FileDeletionService(
                    stores.FileDeletion,
                    stores.Library,
                    stores.Members,
                    permissions,
                    realtime,
                    stores.Omnichannel.Messages,
                    notifiers.Conversations,
                    storage.ForgetFigures,
                    TimeProvider.System,
                    loggerFactory.CreateLogger("Nx.Application.Storage")),
                omnichannelFactory: notifiers => OmnichannelComposition.CreateOmnichannelServices(
                    stores.Omnichannel,
                    stores.Members,
                    notifiers.Conversations,
                    TimeProvider.System,
                    loggerFactory.CreateLogger("Nx.Application.Omnichannel"),
                    stores.Routing,
                    pageTokenProtector,
                    new PostgresAccessTokenAccountStore(dataSource),
                    options.ChannelPolls,
                    options.FriendAnswers),
                omniRoutingFactory: (notifiers, presence) => routingSlot.Service = OmnichannelComposition.CreateRoutingService(
                    stores.Omnichannel,
                    stores.Routing,
                    stores.Members,
                    notifiers.Conversations,
                    notifiers.Routing,
                    presence,
                    loggerFactory),
                omniAudienceResolver: stores.Audience,
                omniTagFactory: notifiers => OmnichannelComposition.CreateTagService(
                    stores.Tags,
                    stores.Inbox,
                    stores.Members,
                    notifiers.Conversations,
                    notifiers.Catalogs,
                    TimeProvider.System,
                    loggerFactory),
                omniQuickReplyFactory: notifiers => OmnichannelComposition.CreateQuickReplyService(
                    stores.Omnichannel,
                    stores.QuickReplies,
                    stores.StorageObjects,
                    stores.Members,
                    notifiers.Catalogs,
                    TimeProvider.System,
                    loggerFactory),
                omniProxyFactory: () => OmnichannelComposition.CreateEgressProxyService(
                    stores.Omnichannel,
                    stores.Members,
                    proxyProtector,
                    TimeProvider.System,
                    serverCountry),
                pushDeviceService: new PushDeviceService(stores.Push),
                auditLogService: new AuditLogService(stores.Identity.Audit),
                staffRecordService: IdentityComposition.CreateStaffRecordService(
                    dataSource,
                    staffProtector,
                    new MemberProvisioning(stores.Members, stores.Identity.Roles, stores.Identity.Organizations, TimeProvider.System),
                    loggerFactory),
                peopleService: IdentityComposition.CreatePeopleService(dataSource, staffProtector, loggerFactory),
                staffReminderService: IdentityComposition.CreateStaffReminderService(dataSource),
                staffFileService: IdentityComposition.CreateStaffFileService(
                    dataSource,
                    storage.StaffFiles,
                    IdentityComposition.ResolveStorageEncryptedAtRest(options.StorageEncryptedAtRest, logger)),
                privacyNoticeService: new PrivacyNoticeService(stores.Identity.PrivacyNotices, TimeProvider.System),
                localDataKeyShareService: new LocalDataKeyShareService(stores.Identity.LocalDataKeyShares, TimeProvider.System),
                memberAdminFactory: realtime => IdentityComposition.CreateMemberAdminService(stores, realtime),
                dataSubjectFactory: realtime => IdentityComposition.CreateDataSubjectService(stores, storage, realtime, dataSubjectSettings),
                organizationUnitFactory: realtime => IdentityComposition.CreateOrganizationUnitService(
                    IdentityComposition.CreateOrganizationUnitStore(dataSource),
                    realtime,
                    TimeProvider.System,
                    logger,
                    stores.Chat.Rooms),
                organizationSettingsFactory: organizationRealtime => IdentityComposition.CreateOrganizationSettingsService(
                    stores.Identity.Organizations,
                    organizationRealtime,
                    TimeProvider.System,
                    stores.Identity.Sessions,
                    openSessions),
                announcementFactory: announcementRealtime => announcements = IdentityComposition.CreateAnnouncementService(
                    stores.Identity.Announcements,
                    announcementRealtime,
                    TimeProvider.System),
                omniInboxFactory: notifiers => OmnichannelComposition.CreateContactService(
                    stores.Inbox,
                    stores.Members,
                    notifiers.Contacts,
                    notifiers.Deals,
                    notifiers.FollowUps,
                    TimeProvider.System,
                    loggerFactory),
                omniDealFactory: notifiers => OmnichannelComposition.CreateDealService(
                    stores.Deals,
                    stores.Inbox,
                    stores.Members,
                    notifiers.Deals,
                    TimeProvider.System,
                    loggerFactory),
                omniDealPipelineFactory: notifiers => OmnichannelComposition.CreateDealPipelineService(
                    stores.DealStages,
                    stores.DealPipelines,
                    stores.Members,
                    notifiers.Deals,
                    TimeProvider.System,
                    loggerFactory),
                omniFollowUpFactory: (notifiers, permissions) => OmnichannelComposition.CreateFollowUpService(
                    stores.Omnichannel,
                    stores.FollowUps,
                    stores.Inbox,
                    stores.Members,
                    permissions,
                    notifiers.FollowUps,
                    TimeProvider.System,
                    loggerFactory),
                omniFriendRequestFactory: () => OmnichannelComposition.CreateFriendRequestService(
                    stores.Omnichannel,
                    new PostgresChannelFriendRequestStore(dataSource),
                    new PostgresAuditLogWriter(dataSource),
                    stores.Members,
                    options.FriendRequests,
                    TimeProvider.System,
                    loggerFactory,
                    new PostgresChannelFriendInviteStore(dataSource)),
                omniFriendInviteFactory: () => OmnichannelComposition.CreateFriendInviteService(
                    stores.Omnichannel,
                    new PostgresChannelFriendRequestStore(dataSource),
                    new PostgresChannelFriendInviteStore(dataSource),
                    new PostgresAuditLogWriter(dataSource),
                    stores.Members,
                    options.FriendAnswers,
                    TimeProvider.System,
                    loggerFactory),
                omniPollFactory: () => OmnichannelComposition.CreateChannelPollService(
                    stores.Omnichannel,
                    stores.Members,
                    options.ChannelPolls,
                    TimeProvider.System),
                omniPollActionFactory: () => OmnichannelComposition.CreateChannelPollActionService(
                    stores.Omnichannel,
                    stores.Members,
                    new PostgresAuditLogWriter(dataSource),
                    options.ChannelPolls,
                    TimeProvider.System),
                omniNotifiersCreated: created => omnichannelNotifiers = created,
                careReportService: new CareReportService(stores.Members, new PostgresCareReportStore(dataSource)),
                customerListService: new CustomerListService(new PostgresCustomerListStore(dataSource), stores.Members, TimeProvider.System),
                inboxFilterService: new InboxFilterService(new PostgresInboxFilterStore(dataSource), new CallerAccessGuard(stores.Members, stores.Omnichannel.Conversations)),
                customerBookService: new CustomerBookService(
                    new PostgresCustomerBookStore(dataSource),
                    stores.Inbox,
                    stores.Members,
                    new PostgresAuditLogWriter(dataSource),
                    TimeProvider.System));

            openSessions.Inner = new OpenSessionConnections(runtime.ConnectionRegistry);

            await using (runtime.ConfigureAwait(false))
            {
                using HostWorkers workers = HostWorkers.Start(
                    options, loggerFactory, dataSource, stores, storage, runtime, routingSlot.Service, omnichannelNotifiers, dataSubjectSettings, announcements, cts.Token);
                try
                {
                    await Program.RunRuntimeAsync(runtime, options, logger, cts.Token).ConfigureAwait(false);
                }
                finally
                {
                    await cts.CancelAsync().ConfigureAwait(false);
                    await workers.WhenAllAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Captures the routing service built as a side effect of the host build so the workers can use it afterwards.</summary>
    private sealed class RoutingServiceSlot
    {
        public IRoutingService? Service { get; set; }
    }
}
