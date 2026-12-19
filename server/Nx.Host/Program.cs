// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Identity;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Push;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Domain.Identity;
using Nx.Domain.Storage;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.DataSubjects;
using Nx.Host.Internal;
using Nx.Host.Omnichannel;
using Nx.Host.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Push;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Storage;

namespace Nx.Host;

/// <summary>
/// Entry point for the Nx Nalix realtime server host.
/// </summary>
public static class Program
{
    /// <summary>
    /// Starts the Nx realtime WebSocket server host.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    public static async Task Main(string[] args)
    {
        _ = args;

        using ILoggerFactory loggerFactory = LoggerFactory.Create(static b =>
            _ = b.SetMinimumLevel(LogLevel.Information).AddConsole());

        ILogger logger = loggerFactory.CreateLogger("Nx.Host");
        HostOptions options = HostOptions.FromEnvironment();

        using CancellationTokenSource cts = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        if (options.MigrateOnly)
        {
            Environment.ExitCode = await RunMigrateOnlyAsync(options, logger, cts.Token).ConfigureAwait(false);
            return;
        }

        string? identityKeyError = options.ValidateIdentityKeyPath();
        if (identityKeyError is not null)
        {
            logger.IdentityKeyPathInvalid(identityKeyError);
            Environment.ExitCode = 78;
            return;
        }

        if (options.CertificatePath is { Length: > 0 } certificatePath)
        {
            if (File.Exists(certificatePath))
            {
                logger.IdentityKeyFound(certificatePath);
            }
            else
            {
                logger.IdentityKeyMissing(certificatePath);
            }
        }

        if (string.IsNullOrWhiteSpace(options.PostgresConnectionString))
        {
            HostRuntime runtime = Startup.BuildHost(options, logger);
            await using (runtime.ConfigureAwait(false))
            {
                await RunRuntimeAsync(runtime, options, logger, cts.Token).ConfigureAwait(false);
            }

            return;
        }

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
                await SqlMigrationRunner.MigrateAsync(dataSource, cts.Token).ConfigureAwait(false);
            }

            PostgresIdentityStores identity = new(dataSource);
            PostgresMemberDirectory store = identity.Members;
            ChatStores chatStores = ChatComposition.CreateStores(dataSource);
            PostgresStorageObjectStore storageObjectStore = new(dataSource);
            OmnichannelStores omnichannelStores = OmnichannelComposition.CreateStores(dataSource);
            RoutingStores omniRoutingStores = OmnichannelComposition.CreateRoutingStores(dataSource);
            PostgresTagStore omniTagStore = new(dataSource);
            PostgresQuickReplyStore omniQuickReplyStore = new(dataSource);
            PostgresInboxQueryStore omniInboxQueryStore = new(dataSource);
            PostgresPushDeliveryStore pushStore = new(dataSource);
            AudienceResolver omniAudienceResolver = OmnichannelComposition.CreateAudienceResolver(omnichannelStores, omniRoutingStores);
            IRoutingService? omniRoutingService = null;
            string storageSecret = options.StorageTicketSecret
                ?? (string.Equals(options.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase)
                    ? HmacKeccakStorageTicketSigner.DeriveDevelopmentDefaultSecret()
                    : string.Empty);
            HmacKeccakStorageTicketSigner? storageSigner = string.IsNullOrWhiteSpace(storageSecret)
                ? null
                : new HmacKeccakStorageTicketSigner(storageSecret);
            IPageTokenProtector? pageTokenProtector = OmnichannelComposition.CreatePageTokenProtector(options.PageTokenKey, logger);
            // Zeroes the Page-token working key after the runtime and workers have stopped.
            using IDisposable? pageTokenProtectorScope = pageTokenProtector as IDisposable;
            using System.Net.Http.HttpClient sidecarHttp = new();
            Nx.Abstractions.Storage.IStoredObjectInspector? storageInspector = storageSigner is null
                ? null
                : !string.IsNullOrWhiteSpace(options.SidecarInternalUrl)
                    ? new SidecarStoredObjectInspector(sidecarHttp, options.SidecarInternalUrl, storageSigner, TimeProvider.System)
                    : PostgresRuntimeRoleGuard.IsDevelopment(options.EnvironmentName) ? null : new UnavailableStoredObjectInspector();
            if (storageInspector is UnavailableStoredObjectInspector || storageSigner is null)
            {
                logger.StorageVerificationUnconfigured();
            }

            StorageService? storageService = storageSigner is null
                ? null
                : new StorageService(
                    storageObjectStore,
                    chatStores.Rooms,
                    store,
                    storageSigner,
                    TimeProvider.System,
                    options.SidecarPublicUrl,
                    OmnichannelComposition.CreateMediaAccess(omnichannelStores, omniRoutingStores),
                    storageInspector);
            Nx.Abstractions.Storage.IStoredObjectWriter storageWriter = storageSigner is not null && !string.IsNullOrWhiteSpace(options.SidecarInternalUrl)
                ? new SidecarStoredObjectWriter(sidecarHttp, options.SidecarInternalUrl, storageSigner, TimeProvider.System)
                : new UnavailableStoredObjectWriter();
            DataSubjectSettings dataSubjectSettings = options.DataSubjects.ToSettings();
            ConnectionAuthThrottle authThrottle = new();

            if (!string.IsNullOrWhiteSpace(options.BootstrapOrganizationSlug)
                && !string.IsNullOrWhiteSpace(options.BootstrapOwnerEmail)
                && !string.IsNullOrWhiteSpace(options.BootstrapOwnerPassword))
            {
                ServerBootstrapService bootstrapper = new(identity.Organizations, store, identity.Credentials, identity.Roles, TimeProvider.System);
                _ = await bootstrapper.BootstrapAsync(
                    new BootstrapOrganizationCommand
                    {
                        OrganizationSlug = options.BootstrapOrganizationSlug,
                        OrganizationName = options.BootstrapOrganizationName ?? options.BootstrapOrganizationSlug,
                        OwnerEmail = options.BootstrapOwnerEmail,
                        OwnerDisplayName = options.BootstrapOwnerDisplayName ?? "Owner",
                        OwnerPassword = options.BootstrapOwnerPassword,
                    },
                    cts.Token).ConfigureAwait(false);
            }

            HostRuntime runtime = Startup.BuildHost(
                options,
                logger,
                realtime =>
                {
                    MemberPermissionResolver permissionResolver = new(identity.Roles, identity.RoleBatch, store, realtime, TimeProvider.System);
                    OrganizationRbacService rbacService = new(
                        identity.Roles,
                        store,
                        permissionResolver,
                        realtime,
                        TimeProvider.System);
                    MemberAccountService memberAccountService = new(
                        store,
                        identity.Credentials,
                        identity.Roles,
                        identity.Sessions,
                        realtime,
                        TimeProvider.System,
                        storageObjectStore,
                        pushStore);
                    IdentitySessionService service = new(
                        identity.Organizations,
                        store,
                        identity.Sessions,
                        authThrottle,
                        permissionResolver,
                        realtime,
                        TimeProvider.System,
                        loggerFactory.CreateLogger<IdentitySessionService>(),
                        pushStore,
                        identity.AuditWriter);
                    return new IdentityServices
                    {
                        Sessions = service,
                        Members = memberAccountService,
                        Rbac = rbacService,
                        PermissionResolver = permissionResolver,
                        OnConnectionRemoved = authThrottle.ClearConnection,
                    };
                },
                chatPresenceFactory: (realtime, presence) => ChatComposition.CreateChatServices(
                    chatStores,
                    store,
                    realtime,
                    TimeProvider.System,
                    loggerFactory.CreateLogger("Nx.Application.Chat"),
                    storageObjectStore,
                    identity.Organizations,
                    presence),
                storageService: storageService,
                omnichannelFactory: notifier => OmnichannelComposition.CreateOmnichannelService(
                    omnichannelStores,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<OmnichannelService>(),
                    omniRoutingStores,
                    pageTokenProtector,
                    new PostgresFacebookPageAccountStore(dataSource)),
                omniRoutingFactory: (notifier, presence) => omniRoutingService = OmnichannelComposition.CreateRoutingService(
                    omnichannelStores,
                    omniRoutingStores,
                    store,
                    notifier,
                    presence,
                    TimeProvider.System,
                    loggerFactory),
                omniAudienceResolver: omniAudienceResolver,
                omniTagFactory: notifier => OmnichannelComposition.CreateTagService(
                    omniTagStore,
                    omniInboxQueryStore,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory),
                omniQuickReplyFactory: notifier => OmnichannelComposition.CreateQuickReplyService(
                    omnichannelStores,
                    omniQuickReplyStore,
                    storageObjectStore,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory),
                pushDeviceService: new PushDeviceService(pushStore),
                auditLogService: new AuditLogService(identity.Audit),
                privacyNoticeService: new PrivacyNoticeService(identity.PrivacyNotices, TimeProvider.System),
                memberAdminFactory: realtime => new MemberAdminService(
                    store,
                    identity.Administration,
                    identity.Sessions,
                    new MemberPermissionResolver(identity.Roles, identity.RoleBatch, store, realtime, TimeProvider.System),
                    realtime,
                    TimeProvider.System,
                    pushStore,
                    identity.DataSubjects.State),
                dataSubjectFactory: realtime => new DataSubjectService(
                    identity.DataSubjects.Requests,
                    identity.DataSubjects.State,
                    store,
                    new MemberPermissionResolver(identity.Roles, identity.RoleBatch, store, realtime, TimeProvider.System),
                    storageObjectStore,
                    storageWriter,
                    identity.AuditWriter,
                    TimeProvider.System,
                    dataSubjectSettings),
                organizationUnitFactory: realtime => IdentityComposition.CreateOrganizationUnitService(
                    IdentityComposition.CreateOrganizationUnitStore(dataSource),
                    realtime,
                    TimeProvider.System,
                    logger),
                organizationSettingsFactory: () => IdentityComposition.CreateOrganizationSettingsService(
                    identity.Organizations,
                    TimeProvider.System),
                omniInboxFactory: notifier => OmnichannelComposition.CreateInboxService(
                    omniInboxQueryStore,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory));

            await using (runtime.ConfigureAwait(false))
            {
                IOmnichannelRealtimeNotifier omnichannelNotifier = runtime.RealtimePublisher as IOmnichannelRealtimeNotifier
                    ?? throw new InvalidOperationException("The realtime publisher must implement the omnichannel notifier.");
                using OmnichannelInboundWorker inboundWorker = new(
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
                    omniRoutingService,
                    omniInboxQueryStore);
                OmnichannelRoutingWorker routingWorker = new(
                    omnichannelStores.Registry,
                    omniRoutingService ?? throw new InvalidOperationException("The omnichannel routing service must be composed."),
                    TimeProvider.System,
                    TimeSpan.FromSeconds(15),
                    loggerFactory.CreateLogger<OmnichannelRoutingWorker>());
                OmnichannelEventRelay eventRelay = new(
                    omnichannelStores.Accounts,
                    omnichannelStores.Commands,
                    omnichannelStores.Messages,
                    new PostgresNotificationListener(options.PostgresConnectionString, errorObserver: OmnichannelHostLogging.ListenerErrorObserver(loggerFactory.CreateLogger<OmnichannelEventRelay>(), "relay")),
                    omnichannelNotifier,
                    loggerFactory.CreateLogger<OmnichannelEventRelay>());
                Task inboundTask = inboundWorker.RunAsync(cts.Token);
                Task relayTask = eventRelay.RunAsync(cts.Token);
                Task routingTask = routingWorker.RunAsync(cts.Token);
                Task storageSweepTask = storageInspector is null or UnavailableStoredObjectInspector
                    ? Task.CompletedTask
                    : new StoragePendingObjectSweeper(
                        storageObjectStore,
                        storageInspector,
                        TimeProvider.System,
                        TimeSpan.FromMinutes(10),
                        StorageDomainPolicy.PendingUploadRetention,
                        100,
                        loggerFactory.CreateLogger<StoragePendingObjectSweeper>()).RunAsync(cts.Token);
                Task retentionTask = !options.Retention.Enabled
                    ? Task.CompletedTask
                    : new RetentionPurgeWorker(
                        new RetentionPurgeService(
                            new PostgresRetentionStore(dataSource),
                            storageObjectStore,
                            storageInspector is null or UnavailableStoredObjectInspector ? null : storageInspector,
                            new GlobalRetentionPolicyProvider(options.Retention.ToPolicy()),
                            TimeProvider.System,
                            loggerFactory.CreateLogger<RetentionPurgeService>(),
                            options.Retention.BatchSize),
                        options.Retention,
                        TimeProvider.System,
                        loggerFactory.CreateLogger<RetentionPurgeWorker>()).RunAsync(cts.Token);

                Task dataSubjectTask = new DataSubjectWorker(
                    storageObjectStore,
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
                        storageWriter,
                        TimeProvider.System,
                        dataSubjectSettings,
                        loggerFactory.CreateLogger<DataSubjectJobRunner>()),
                    options.DataSubjects,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<DataSubjectWorker>()).RunAsync(cts.Token);

                try
                {
                    await RunRuntimeAsync(runtime, options, logger, cts.Token).ConfigureAwait(false);
                }
                finally
                {
                    await cts.CancelAsync().ConfigureAwait(false);
                    await Task.WhenAll(inboundTask, relayTask, routingTask, storageSweepTask, retentionTask, dataSubjectTask).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Owner-role migration job (<c>NX_MIGRATE_ONLY=true</c>): never builds or starts the server.
    /// </summary>
    /// <returns><c>0</c> on success; <c>78</c> without a connection string; <c>1</c> when migration fails.</returns>
    internal static async Task<int> RunMigrateOnlyAsync(HostOptions options, ILogger logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.PostgresConnectionString))
        {
            logger.MigrateOnlyConnectionStringMissing();
            return 78;
        }

        try
        {
            NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(options.PostgresConnectionString, options.PostgresDataSource);
            await using (dataSource.ConfigureAwait(false))
            {
                await SqlMigrationRunner.MigrateAsync(dataSource, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string exceptionType = ex.GetType().Name;
            logger.MigrationFailed(exceptionType);
            return 1;
        }

        logger.MigrationsAppliedExiting();
        return 0;
    }

    private static async Task RunRuntimeAsync(
        HostRuntime runtime,
        HostOptions options,
        ILogger logger,
        CancellationToken ct)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            string publicKeyHex = Startup.GetServerPublicKeyHex();
            logger.HostStarting(options.WebSocketHost, options.WebSocketPort, options.WebSocketPath, publicKeyHex);
        }

        await runtime.Application.RunAsync(ct).ConfigureAwait(false);
    }
}
