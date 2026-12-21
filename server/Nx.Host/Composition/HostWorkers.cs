// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Identity;
using Nx.Domain.Identity;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Domain.Storage;
using Nx.Host.Configuration;
using Nx.Host.DataSubjects;
using Nx.Host.Omnichannel;
using Nx.Host.Retention;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Retention;

namespace Nx.Host.Composition;

/// <summary>Starts and owns the six background workers of the PostgreSQL-backed host.</summary>
internal sealed class HostWorkers : IDisposable
{
    private readonly OmnichannelInboundWorker _inboundWorker;
    private readonly Task _inboundTask;
    private readonly Task _relayTask;
    private readonly Task _routingTask;
    private readonly Task _storageSweepTask;
    private readonly Task _retentionTask;
    private readonly Task _dataSubjectTask;

    private HostWorkers(
        OmnichannelInboundWorker inboundWorker,
        Task inboundTask,
        Task relayTask,
        Task routingTask,
        Task storageSweepTask,
        Task retentionTask,
        Task dataSubjectTask)
    {
        this._inboundWorker = inboundWorker;
        this._inboundTask = inboundTask;
        this._relayTask = relayTask;
        this._routingTask = routingTask;
        this._storageSweepTask = storageSweepTask;
        this._retentionTask = retentionTask;
        this._dataSubjectTask = dataSubjectTask;
    }

    /// <summary>Creates and starts the workers in the order inbound, relay, routing, storage sweep, retention, data subject.</summary>
    /// <param name="options">The host options.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="dataSource">The PostgreSQL data source.</param>
    /// <param name="stores">The composed stores.</param>
    /// <param name="storage">The composed storage collaborators.</param>
    /// <param name="runtime">The started host runtime.</param>
    /// <param name="routing">The routing service captured while the host was built.</param>
    /// <param name="dataSubjectSettings">The data-subject settings.</param>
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
        DataSubjectSettings dataSubjectSettings,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.PostgresConnectionString);
        ArgumentNullException.ThrowIfNull(routing);
        OmnichannelStores omnichannelStores = stores.Omnichannel;
        Nx.Infrastructure.Persistence.Identity.PostgresIdentityStores identity = stores.Identity;
        IOmnichannelRealtimeNotifier omnichannelNotifier = runtime.RealtimePublisher as IOmnichannelRealtimeNotifier
            ?? throw new InvalidOperationException("The realtime publisher must implement the omnichannel notifier.");
        OmnichannelInboundWorker inboundWorker = new(
            omnichannelStores.Registry,
            omnichannelStores.InboundEvents,
            omnichannelStores.InboundMessages,
            omnichannelStores.Media,
            omnichannelStores.Conversations,
            omnichannelStores.Messages,
            omnichannelStores.MessageStates,
            new PostgresNotificationListener(options.PostgresConnectionString, errorObserver: OmnichannelHostLogging.ListenerErrorObserver(loggerFactory.CreateLogger<OmnichannelInboundWorker>(), "inbound")),
            omnichannelNotifier,
            TimeProvider.System,
            TimeSpan.FromSeconds(30),
            loggerFactory.CreateLogger<OmnichannelInboundWorker>(),
            routing,
            stores.InboxQuery);
        OmnichannelRoutingWorker routingWorker = new(
            omnichannelStores.Registry,
            routing,
            TimeProvider.System,
            TimeSpan.FromSeconds(15),
            loggerFactory.CreateLogger<OmnichannelRoutingWorker>(),
            new PostgresChannelFriendRequestStore(dataSource));
        OmnichannelEventRelay eventRelay = new(
            omnichannelStores.Accounts,
            omnichannelStores.Commands,
            omnichannelStores.Messages,
            new PostgresNotificationListener(options.PostgresConnectionString, errorObserver: OmnichannelHostLogging.ListenerErrorObserver(loggerFactory.CreateLogger<OmnichannelEventRelay>(), "relay")),
            omnichannelNotifier,
            omnichannelStores.Markers,
            loggerFactory.CreateLogger<OmnichannelEventRelay>());
        Task inboundTask = inboundWorker.RunAsync(ct);
        Task relayTask = eventRelay.RunAsync(ct);
        Task routingTask = routingWorker.RunAsync(ct);
        Task storageSweepTask = storage.Inspector is null or UnavailableStoredObjectInspector
            ? Task.CompletedTask
            : new StoragePendingObjectSweeper(
                stores.StorageObjects,
                storage.Inspector,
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
                    stores.StorageObjects,
                    storage.Inspector is null or UnavailableStoredObjectInspector ? null : storage.Inspector,
                    new GlobalRetentionPolicyProvider(options.Retention.ToPolicy()),
                    TimeProvider.System,
                    loggerFactory.CreateLogger<RetentionPurgeService>(),
                    options.Retention.BatchSize),
                options.Retention,
                TimeProvider.System,
                loggerFactory.CreateLogger<RetentionPurgeWorker>()).RunAsync(ct);
        Task dataSubjectTask = new DataSubjectWorker(
            stores.StorageObjects,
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

        return new HostWorkers(inboundWorker, inboundTask, relayTask, routingTask, storageSweepTask, retentionTask, dataSubjectTask);
    }

    /// <summary>Awaits every worker task in the order inbound, relay, routing, storage sweep, retention, data subject.</summary>
    internal Task WhenAllAsync()
        => Task.WhenAll(this._inboundTask, this._relayTask, this._routingTask, this._storageSweepTask, this._retentionTask, this._dataSubjectTask);

    /// <inheritdoc />
    public void Dispose() => this._inboundWorker.Dispose();
}
