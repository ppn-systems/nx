// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Inbox;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Omnichannel.Tags;
using Nx.Application.Push;
using Nx.Application.Storage;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Internal;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Push;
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
            if (options.AutoMigrate)
            {
                await SqlMigrationRunner.MigrateAsync(dataSource, cts.Token).ConfigureAwait(false);
            }

            PostgresIdentityStores identity = new(dataSource);
            PostgresMemberDirectory store = identity.Members;
            ChatStores chatStores = ChatComposition.CreateStores(dataSource);
            PostgresStorageObjectStore storageObjectStore = new(dataSource);
            OmnichannelStores omnichannelStores = OmnichannelComposition.CreateStores(dataSource);
            PostgresOmniRoutingStore omniRoutingStore = new(dataSource);
            PostgresOmniTagStore omniTagStore = new(dataSource);
            PostgresOmniQuickReplyStore omniQuickReplyStore = new(dataSource);
            PostgresOmniInboxQueryStore omniInboxQueryStore = new(dataSource);
            PostgresPushDeliveryStore pushStore = new(dataSource);
            OmniAudienceResolver omniAudienceResolver = new(omnichannelStores.Conversations, omniRoutingStore);
            IOmniRoutingService? omniRoutingService = null;
            string storageSecret = options.StorageTicketSecret
                ?? (string.Equals(options.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase)
                    ? HmacKeccakStorageTicketSigner.DeriveDevelopmentDefaultSecret()
                    : string.Empty);
            StorageService? storageService = string.IsNullOrWhiteSpace(storageSecret)
                ? null
                : new StorageService(
                    storageObjectStore,
                    chatStores.Rooms,
                    store,
                    new HmacKeccakStorageTicketSigner(storageSecret),
                    TimeProvider.System,
                    options.SidecarPublicUrl,
                    new OmniMediaAccess(omnichannelStores.Media, omniRoutingStore));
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
                    OrganizationRbacService rbacService = new(
                        identity.Roles,
                        store,
                        new MemberPermissionResolver(identity.Roles, store, realtime, TimeProvider.System),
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
                        memberAccountService,
                        authThrottle,
                        rbacService,
                        realtime,
                        TimeProvider.System,
                        loggerFactory.CreateLogger<IdentitySessionService>(),
                        pushStore);
                    return (service, rbacService, authThrottle.ClearConnection);
                },
                chatFactory: realtime => ChatComposition.CreateChatRoomService(
                    chatStores,
                    store,
                    realtime,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<ChatRoomService>(),
                    storageObjectStore),
                storageService: storageService,
                omnichannelFactory: notifier => OmnichannelComposition.CreateOmnichannelService(
                    omnichannelStores,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<OmnichannelService>(),
                    omniRoutingStore),
                omniRoutingFactory: (notifier, presence) => omniRoutingService = new OmniRoutingService(
                    omnichannelStores.Accounts,
                    omnichannelStores.Conversations,
                    omniRoutingStore,
                    store,
                    notifier,
                    presence,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<OmniRoutingService>()),
                omniAudienceResolver: omniAudienceResolver,
                omniTagFactory: notifier => new OmniTagService(
                    omniTagStore,
                    omnichannelStores.Conversations,
                    omniRoutingStore,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<OmniTagService>()),
                omniQuickReplyFactory: notifier => new OmniQuickReplyService(
                    omniQuickReplyStore,
                    storageObjectStore,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<OmniQuickReplyService>()),
                pushDeviceService: new PushDeviceService(pushStore),
                auditLogService: new AuditLogService(identity.Audit),
                memberAdminFactory: realtime => new MemberAdminService(
                    store,
                    identity.Administration,
                    identity.Sessions,
                    new MemberPermissionResolver(identity.Roles, store, realtime, TimeProvider.System),
                    realtime,
                    TimeProvider.System,
                    pushStore),
                omniInboxFactory: notifier => new OmniInboxService(
                    omniInboxQueryStore,
                    omnichannelStores.Conversations,
                    omniRoutingStore,
                    store,
                    notifier,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<OmniInboxService>()));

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
                    new PostgresNotificationListener(options.PostgresConnectionString),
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
                    new PostgresNotificationListener(options.PostgresConnectionString),
                    omnichannelNotifier,
                    loggerFactory.CreateLogger<OmnichannelEventRelay>());
                Task inboundTask = inboundWorker.RunAsync(cts.Token);
                Task relayTask = eventRelay.RunAsync(cts.Token);
                Task routingTask = routingWorker.RunAsync(cts.Token);

                try
                {
                    await RunRuntimeAsync(runtime, options, logger, cts.Token).ConfigureAwait(false);
                }
                finally
                {
                    await cts.CancelAsync().ConfigureAwait(false);
                    await Task.WhenAll(inboundTask, relayTask, routingTask).ConfigureAwait(false);
                }
            }
        }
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
