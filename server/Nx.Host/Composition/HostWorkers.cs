// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Sessions;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Storage;
using Nx.Handlers.Session;
using Nx.Host.Announcements;
using Nx.Host.Configuration;
using Nx.Host.DataSubjects;
using Nx.Host.Omnichannel;
using Nx.Host.Reminders;
using Nx.Host.Retention;
using Nx.Host.Sessions;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Retention;

namespace Nx.Host.Composition;

/// <summary>Starts and owns the eleven background workers of the PostgreSQL-backed host.</summary>
internal sealed class HostWorkers : IDisposable
{
    private readonly OmnichannelInboundWorker _inboundWorker;
    private readonly Task[] _tasks;

    private HostWorkers(OmnichannelInboundWorker inboundWorker, Task[] tasks)
    {
        _inboundWorker = inboundWorker;
        _tasks = tasks;
    }

    /// <summary>Creates and starts the workers in the order inbound, relay, routing, action expiry, storage sweep, retention, data subject, open session, announcement, reminder, follow-up.</summary>
    /// <param name="options">The host options.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="dataSource">The PostgreSQL data source.</param>
    /// <param name="stores">The composed stores.</param>
    /// <param name="storage">The composed storage collaborators.</param>
    /// <param name="runtime">The started host runtime.</param>
    /// <param name="routing">The routing service captured while the host was built.</param>
    /// <param name="notifiers">The omnichannel notifiers captured while the host was built.</param>
    /// <param name="dataSubjectSettings">The data-subject settings.</param>
    /// <param name="announcements">The announcement service captured while the host was built.</param>
    /// <param name="ct">Cancellation token that stops the workers.</param>
    /// <returns>The running workers; every validation that can throw runs before the inbound worker is constructed.</returns>
    internal static HostWorkers Start(
        HostOptions options,
        ILoggerFactory loggerFactory,
        NpgsqlDataSource dataSource,
        PostgresStores stores,
        StorageServices storage,
        HostRuntime runtime,
        IRoutingService? routing,
        OmnichannelNotifiers? notifiers,
        DataSubjectSettings dataSubjectSettings,
        IAnnouncementService? announcements,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.PostgresConnectionString);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(notifiers);
        ArgumentNullException.ThrowIfNull(announcements);
        OmnichannelStores omnichannelStores = stores.Omnichannel;
        Nx.Infrastructure.Persistence.Identity.PostgresIdentityStores identity = stores.Identity;
        OmnichannelInboundWorker inboundWorker = new(
            stores.OrganizationDirectory,
            omnichannelStores.InboundEvents,
            omnichannelStores.InboundMessages,
            omnichannelStores.Media,
            omnichannelStores.Conversations,
            omnichannelStores.Messages,
            new PostgresNotificationListener(options.PostgresConnectionString, errorObserver: OmnichannelHostLogging.ListenerErrorObserver(loggerFactory.CreateLogger<OmnichannelInboundWorker>(), "inbound")),
            notifiers.Conversations,
            notifiers.Contacts,
            notifiers.Deals,
            TimeProvider.System,
            TimeSpan.FromSeconds(30),
            loggerFactory.CreateLogger<OmnichannelInboundWorker>(),
            routing,
            stores.Inbox);
        OmnichannelRoutingWorker routingWorker = new(
            stores.OrganizationDirectory,
            routing,
            TimeProvider.System,
            TimeSpan.FromSeconds(15),
            loggerFactory.CreateLogger<OmnichannelRoutingWorker>());
        ConnectorActionExpiryWorker actionExpiryWorker = new(
            stores.OrganizationDirectory.ListOrganizationIdsAsync,
            new PostgresChannelFriendRequestStore(dataSource),
            omnichannelStores.PollActions,
            TimeProvider.System,
            TimeSpan.FromSeconds(15),
            loggerFactory.CreateLogger<ConnectorActionExpiryWorker>());
        OmnichannelEventRelay eventRelay = new(
            omnichannelStores.Accounts,
            omnichannelStores.Commands,
            omnichannelStores.Messages,
            new PostgresNotificationListener(options.PostgresConnectionString, errorObserver: OmnichannelHostLogging.ListenerErrorObserver(loggerFactory.CreateLogger<OmnichannelEventRelay>(), "relay")),
            notifiers.Conversations,
            notifiers.ChannelAccounts,
            omnichannelStores.Markers,
            stores.Inbox,
            notifiers.Contacts,
            loggerFactory.CreateLogger<OmnichannelEventRelay>(),
            omnichannelStores.PollActions);
        Task inboundTask = inboundWorker.RunAsync(ct);
        Task relayTask = eventRelay.RunAsync(ct);
        Task routingTask = routingWorker.RunAsync(ct);
        Task actionExpiryTask = actionExpiryWorker.RunAsync(ct);
        Task storageSweepTask = storage.ObjectClient is null or UnavailableStoredObjectClient
            ? Task.CompletedTask
            : new StoragePendingObjectSweeper(
                stores.StorageObjectDeletions,
                stores.OrganizationDirectory,
                storage.ObjectClient,
                TimeProvider.System,
                TimeSpan.FromMinutes(10),
                StorageDomainPolicy.PendingUploadRetention,
                100,
                loggerFactory.CreateLogger<StoragePendingObjectSweeper>()).RunAsync(ct);
        Task retentionTask = !options.Retention.Enabled
            ? Task.CompletedTask
            : new RetentionPurgeWorker(
                new RetentionPurgeService(
                    new PostgresRetentionStore(dataSource),
                    stores.StorageObjectDeletions,
                    storage.ObjectClient is null or UnavailableStoredObjectClient ? null : storage.ObjectClient,
                    new GlobalRetentionPolicyProvider(options.Retention.ToPolicy()),
                    TimeProvider.System,
                    loggerFactory.CreateLogger<RetentionPurgeService>(),
                    options.Retention.BatchSize),
                options.Retention,
                TimeProvider.System,
                loggerFactory.CreateLogger<RetentionPurgeWorker>()).RunAsync(ct);
        Task dataSubjectTask = new DataSubjectWorker(
            stores.OrganizationDirectory,
            new DataSubjectJobRunner(
                identity.DataSubjects.Requests,
                identity.DataSubjects.State,
                new DataSubjectExportBuilder(identity.DataSubjects.Exports, TimeProvider.System),
                new DataSubjectErasureRunner(
                    identity.DataSubjects.Requests,
                    identity.DataSubjects.State,
                    identity.DataSubjects.Erasure,
                    runtime.RealtimePublisher,
                    TimeProvider.System),
                storage.Writer,
                TimeProvider.System,
                dataSubjectSettings,
                loggerFactory.CreateLogger<DataSubjectJobRunner>()),
            options.DataSubjects,
            TimeProvider.System,
            loggerFactory.CreateLogger<DataSubjectWorker>()).RunAsync(ct);

        Task openSessionTask = new OpenSessionWorker(
            new OpenSessionPass(
                identity.Organizations,
                identity.Sessions,
                new OpenSessionConnections(runtime.ConnectionRegistry),
                TimeProvider.System,
                loggerFactory.CreateLogger<OpenSessionPass>()),
            TimeProvider.System).RunAsync(ct);

        Task announcementTask = new AnnouncementWorker(
            announcements,
            stores.OrganizationDirectory.ListOrganizationIdsAsync,
            TimeProvider.System,
            loggerFactory.CreateLogger<AnnouncementWorker>()).RunAsync(ct);

        Task reminderTask = new ReminderWorker(
            stores.Chat.Board,
            runtime.RealtimePublisher,
            stores.OrganizationDirectory.ListOrganizationIdsAsync,
            TimeProvider.System,
            loggerFactory.CreateLogger<ReminderWorker>()).RunAsync(ct);

        Task followUpTask = new FollowUpWorker(
            stores.FollowUps,
            notifiers.FollowUps,
            stores.OrganizationDirectory.ListOrganizationIdsAsync,
            TimeProvider.System,
            loggerFactory.CreateLogger<FollowUpWorker>()).RunAsync(ct);

        return new HostWorkers(inboundWorker, [inboundTask, relayTask, routingTask, actionExpiryTask, storageSweepTask, retentionTask, dataSubjectTask, openSessionTask, announcementTask, reminderTask, followUpTask]);
    }

    /// <summary>Awaits every worker task in the order inbound, relay, routing, action expiry, storage sweep, retention, data subject, open session, announcement, reminder, follow-up.</summary>
    internal Task WhenAllAsync() => Task.WhenAll(_tasks);

    /// <inheritdoc />
    public void Dispose() => _inboundWorker.Dispose();
}
