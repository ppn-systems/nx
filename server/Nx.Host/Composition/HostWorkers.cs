// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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
using Nx.Host.Internal;
using Nx.Host.Omnichannel;
using Nx.Host.Reminders;
using Nx.Host.Retention;
using Nx.Host.Sessions;
using Nx.Host.Storage;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Retention;

namespace Nx.Host.Composition;

/// <summary>
/// Starts and owns the eleven background workers of the PostgreSQL-backed host, and logs at once when one ends before the
/// stop. Such a worker is not started again and the host goes on.
/// </summary>
internal sealed class HostWorkers : IDisposable
{
    private readonly IDisposable? _owned;
    private readonly List<Task> _tasks = [];
    private readonly List<Task> _watches = [];

    /// <summary>Takes over workers that were started, each with its name; a switched-off worker has no task.</summary>
    /// <param name="owned">What is disposed with the workers.</param>
    /// <param name="logger">Where a worker that ends before the stop is told.</param>
    /// <param name="stop">The token that stops the workers.</param>
    /// <param name="workers">The names and tasks, in the order the workers were started.</param>
    internal HostWorkers(IDisposable? owned, ILogger logger, CancellationToken stop, params ReadOnlySpan<(string Name, Task? Run)> workers)
    {
        _owned = owned;
        foreach ((string name, Task? run) in workers)
        {
            if (run is not null)
            {
                _tasks.Add(run);
                _watches.Add(WatchAsync(name, run, logger, stop));
            }
        }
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
        Task? storageSweepTask = storage.ObjectClient is null or UnavailableStoredObjectClient
            ? null
            : new StoragePendingSweepWorker(
                new StoragePendingObjectSweeper(
                    stores.StorageObjectDeletions,
                    stores.OrganizationDirectory,
                    storage.ObjectClient,
                    TimeProvider.System,
                    StorageDomainPolicy.PendingUploadRetention,
                    100,
                    loggerFactory.CreateLogger<StoragePendingObjectSweeper>()),
                TimeProvider.System).RunAsync(ct);
        Task? retentionTask = !options.Retention.Enabled
            ? null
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

        return new HostWorkers(
            inboundWorker,
            loggerFactory.CreateLogger<HostWorkers>(),
            ct,
            ("inbound", inboundTask),
            ("relay", relayTask),
            ("routing", routingTask),
            ("action expiry", actionExpiryTask),
            ("storage sweep", storageSweepTask),
            ("retention", retentionTask),
            ("data subject", dataSubjectTask),
            ("open session", openSessionTask),
            ("announcement", announcementTask),
            ("reminder", reminderTask),
            ("follow-up", followUpTask));
    }

    /// <summary>Awaits every worker; the first error of one is thrown to the caller.</summary>
    internal async Task WhenAllAsync()
    {
        // A watch never fails; waiting for them first means every line is written before the host goes on to stop.
        await Task.WhenAll(_watches).ConfigureAwait(false);
        await Task.WhenAll(_tasks).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose() => _owned?.Dispose();

    // The type of an error only: its message can quote a row.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The error is logged here and thrown again by WhenAllAsync.")]
    private static async Task WatchAsync(string name, Task run, ILogger logger, CancellationToken stop)
    {
        try
        {
            await run.ConfigureAwait(false);
            if (!stop.IsCancellationRequested)
            {
                logger.WorkerEnded(name);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Shutdown requested.
        }
        catch (Exception ex)
        {
            logger.WorkerFailed(name, ex.GetType().Name);
        }
    }
}
