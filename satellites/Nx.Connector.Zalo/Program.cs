// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Omnichannel;
using Npgsql;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Commands.Account;
using Nx.Connector.Zalo.Commands.Directory;
using Nx.Connector.Zalo.Commands.Groups;
using Nx.Connector.Zalo.Commands.Messaging;
using Nx.Connector.Zalo.Commands.Tools;
using Nx.Connector.Zalo.Configuration;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Omnichannel.Polls;
using Nx.Infrastructure.Security;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime;
using Nx.Satellites.Runtime.Commands;
using Nx.Satellites.Runtime.Hosting;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Proxies;
using Nx.Connector.Zalo.Markers;

namespace Nx.Connector.Zalo;

/// <summary>
/// Entry point for the Nx Zalo personal-account connector satellite.
/// Communicates with Nx.Host via PostgreSQL inbox/outbox tables and LISTEN/NOTIFY.
/// </summary>
public static class Program
{
    /// <summary>
    /// Starts the Zalo connector satellite and runs until SIGTERM/SIGINT.
    /// </summary>
    public static async Task<int> Main()
    {
        ZaloConnectorOptions options;
        try
        {
            options = ZaloConnectorOptions.Load(static name => Environment.GetEnvironmentVariable(name));
        }
        catch (ConnectorConfigurationException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }

        using ILoggerFactory loggerFactory = LoggerFactory.Create(static builder => builder.AddSimpleConsole());
        ILogger logger = loggerFactory.CreateLogger("Nx.Connector.Zalo");

        using StopSignals shutdown = new();

        NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(options.ConnectionString);
        await using (dataSource.ConfigureAwait(false))
        {
            PostgresRuntimeRoleGuard.RuntimeRoleStatus roleStatus =
                await PostgresRuntimeRoleGuard.InspectAsync(dataSource, shutdown.Token).ConfigureAwait(false);
            if (!PrivilegedRoleGate.Admits(
                    logger, PostgresRuntimeRoleGuard.IsDevelopment(options.Environment), roleStatus.RoleName, roleStatus.IsSuperuser, roleStatus.BypassesRowLevelSecurity))
            {
                return PrivilegedRoleGate.RefusedExitCode;
            }

            PostgresChannelRegistryStore channelRegistry = new(dataSource);
            PostgresOrganizationDirectory organizations = new(dataSource);
            PostgresChannelAccountStore accounts = new(dataSource);
            PostgresChannelAccountAuditStore accountAudit = new(dataSource);
            PostgresConnectorCommandStore connectorCommands = new(dataSource);
            PostgresInboundEventStore inboundEvents = new(dataSource);
            PostgresOutboundJobStore outboundJobs = new(dataSource);
            PostgresReactionJobStore messageActions = new(dataSource);
            PostgresChannelMessageStateStore messageStates = new(dataSource);
            PostgresMediaObjectStore mediaObjects = new(dataSource);
            PostgresContactAvatarStore contactAvatars = new(dataSource);
            using SessionMaterialProtector protector = new(options.SecretKey);
            PostgresNotificationListener listener = new(options.ConnectionString, errorObserver: ConnectorRunLoop.ListenerErrorObserver(logger));
            ZaloUidLeases leases = new(dataSource);
            await using (leases.ConfigureAwait(false))
            {
                ZaloSessionApi sessionApi = new();
                using GuardedMediaDownloader? downloader = options.Media is { } media
                    ? new GuardedMediaDownloader(media.HostSuffixes, media.DownloadCeilingBytes, media.DownloadTimeout, MediaSniffer.SniffContentType) // per-kind caps and type checks live in the rehoster
                    : null;
                using S3MediaBlobStore? blobs = options.Media is { } s3 ? new S3MediaBlobStore(s3.S3) : null;
                using ZaloMediaRehoster? rehoster = downloader is not null && blobs is not null
                    ? new ZaloMediaRehoster(new MediaRehoster(downloader, blobs, mediaObjects, TimeProvider.System, logger), options.Media!.MaxBytes, ZaloMediaOptions.VideoMaxBytes)
                    : null;
                ZaloAvatarRefresher? avatars = rehoster is not null
                    ? new ZaloAvatarRefresher(contactAvatars, sessionApi, rehoster, TimeProvider.System, logger, options.CallTimeout)
                    : null;
                using ZaloGroupDirectory groups = new(sessionApi, TimeProvider.System, logger, options.CallTimeout);
                // Declared before the registry, so it is disposed after it: the accounts stop first, then the waiting recalls end.
                ZaloRecallMarker recalls = new(messageStates, TimeProvider.System, logger);
                await using ConfiguredAsyncDisposable recallsScope = recalls.ConfigureAwait(false);
                ZaloInboundMapper inbound = new(inboundEvents, logger, recalls, rehoster, avatars, new ZaloContentShapeLog(logger, options.LogContentShapes), groups);
                PostgresEgressProxyStore egressProxies = new(dataSource);
                using ChaChaProxyCredentialProtector? proxyCredentials = CreateProxyCredentialProtector(options.ChannelProxyKey, logger);
                ZaloProxyFactory proxies = new(egressProxies, proxyCredentials, TimeProvider.System);
                ZaloConversationMarkerPuller? markerPuller = null;
                PostgresChannelLiveSignalStore liveSignals = new(dataSource);
                ZaloInboundReactionMapper reactionMapper = new(messageStates);
                ZaloRuntimeServices services = new(accounts, protector, new ZaloClientFactory(), sessionApi, inbound, TimeProvider.System, logger)
                {
                    CallTimeout = options.CallTimeout,
                    Proxies = proxies,
                    LiveSignals = liveSignals,
                    Recalls = recalls,
                    Reactions = reactionMapper,
                    OnConversationSync = accountId => markerPuller?.NotifyExternalSync(accountId),
                    OnGroupEvent = (organizationId, accountId, groupEvent) =>
                    {
                        groups.ApplyRealtimeEvent(accountId, groupEvent);
                        if (avatars is not null && !string.IsNullOrEmpty(groupEvent.GroupId) && !string.IsNullOrEmpty(groupEvent.GroupAvatarUrl))
                        {
                            _ = avatars.EnqueueGroup(organizationId, accountId, groupEvent.GroupId, groupEvent.GroupAvatarUrl);
                        }
                    },
                };
                using ZaloRuntimeRegistry registry = new(services, leases, options.MaxAccounts);
                PostgresChannelFriendRequestStore friendRequests = new(dataSource);
                ZaloAccountThrottle providerThrottle = new();
                ZaloHistoryCommandHandler history = new(connectorCommands, services.SessionApi, registry, inbound, providerThrottle, options.HistoryLoadEnabled, options.CallTimeout, TimeProvider.System, logger);
                PostgresChannelPollStore pollStore = new(dataSource);
                ZaloPollTurns pollTurns = new();
                ZaloPollReadCommandHandler polls = new(connectorCommands, pollStore, services.SessionApi, registry, providerThrottle, options.CallTimeout, TimeProvider.System, logger, pollTurns);
                ZaloPollActionCommandHandler pollActions = new(connectorCommands, pollStore, new PostgresChannelPollActionStore(dataSource), services.SessionApi, registry, providerThrottle, pollTurns, options.CallTimeout, TimeProvider.System, logger);
                ZaloCommandResultWriter results = new(connectorCommands, logger);
                ZaloAccountAuditor auditor = new(accountAudit, TimeProvider.System, logger);
                ZaloFriendTurns friendTurns = new();
                ZaloAccountControlApi accountControlApi = new();
                ZaloOperationCommandSupport operationSupport = new(accounts, connectorCommands, registry, mediaObjects, blobs, TimeProvider.System, options.CallTimeout, logger);
                ZaloRichMessagingCommandHandler richMessagingHandler = new(new ZaloRichMessagingApi(), operationSupport);
                ZaloDirectoryAndVoipApi directoryApi = new();
                ZaloCommandRouter router = new(
                    new ZaloLoginCommandHandler(accounts, services.ClientFactory, services.SessionApi, protector, registry, auditor, results, TimeProvider.System, logger, options.CallTimeout, proxies, egressProxies),
                    new ZaloAccountCommandHandler(accounts, registry, auditor, results, registry, services.SessionApi, TimeProvider.System),
                    new ZaloThreadCommandHandler(messageStates, services.SessionApi, registry, TimeProvider.System, results, options.CallTimeout),
                    new ZaloFriendRequestCommandHandler(friendRequests, services.SessionApi, registry, friendTurns, results, TimeProvider.System, logger, options.CallTimeout),
                    new ZaloFriendAnswerCommandHandler(friendRequests, new PostgresChannelFriendInviteStore(dataSource), services.SessionApi, registry, friendTurns, results, TimeProvider.System, logger, options.CallTimeout),
                    history,
                    polls,
                    pollActions,
                    new ZaloProxyCheckCommandHandler(proxies, results),
                    results,
                    new ZaloAccountControlCommandHandler(accountControlApi, operationSupport),
                    new ZaloWorkspaceOperationRouter(
                        operationSupport,
                        richMessagingHandler,
                        new ZaloConversationToolsCommandHandler(new ZaloConversationToolsApi()),
                        new ZaloGroupManagementCommandHandler(new ZaloGroupManagementApi(), operationSupport, directoryApi),
                        new ZaloDirectoryAndVoipCommandHandler(directoryApi)),
                    richMessagingHandler);
                ConnectorCommandPump commands = new(connectorCommands, ChannelKind.ZaloPersonal, router.HandleAsync, TimeProvider.System, logger);
                ZaloOutboundDelivery sender = new(outboundJobs, messageActions, messageStates, accounts, mediaObjects, registry, services.SessionApi, TimeProvider.System, options.SendMinInterval, logger, blobs, callTimeout: options.CallTimeout, mayDeliver: registry.CanSend, proxyRefused: registry.RefuseProxy);
                ZaloConversationMarkerFlusher? markers = null;
                if (options.ConversationMarkerSyncEnabled)
                {
                    ZaloMarkerApi markerApi = new();
                    markers = new ZaloConversationMarkerFlusher(new PostgresConversationMarkerPushStore(dataSource), accounts, registry, markerApi, providerThrottle, TimeProvider.System, options.CallTimeout, logger);
                    markerPuller = new ZaloConversationMarkerPuller(new PostgresConversationMarkerPullStore(dataSource), accounts, registry, markerApi, providerThrottle, TimeProvider.System, options.CallTimeout, logger);
                }

                using ZaloConnectorSupervisor supervisor = new(accounts, channelRegistry, organizations, listener, registry, commands, sender, leases, options.SweepInterval, TimeProvider.System, logger, markers, markerPuller, egressProxies);

                logger.Started(options.Environment);
                Task avatarTask = avatars?.RunAsync(shutdown.Token) ?? Task.CompletedTask;
                await supervisor.RunAsync(shutdown.Token).ConfigureAwait(false);
                await avatarTask.ConfigureAwait(false);
            }
        }

        logger.Stopped();
        return 0;
    }

    // Without a usable key the connector runs: proxies without credentials work, the others are unreadable.
    private static ChaChaProxyCredentialProtector? CreateProxyCredentialProtector(string? base64Key, ILogger logger)
    {
        if (base64Key is null)
        {
            logger.ProxyKeyAbsent();
            return null;
        }

        if (ChaChaProxyCredentialProtector.TryCreate(base64Key, out ChaChaProxyCredentialProtector? protector))
        {
            return protector;
        }

        logger.ProxyKeyInvalid();
        return null;
    }
}
