// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Connector.Messenger.Configuration;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Inbound;
using Nx.Connector.Messenger.Internal;
using Nx.Connector.Messenger.Media;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Runtime;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Security;
using Nx.Satellites.Http;
using Nx.Satellites.Media;

namespace Nx.Connector.Messenger;

/// <summary>
/// Entry point for the Nx Facebook Page Messenger connector satellite.
/// Consumes outbound messages from the PostgreSQL outbox (LISTEN/NOTIFY plus a fallback sweep) and calls the Meta Graph Send API.
/// </summary>
public static class Program
{
    /// <summary>
    /// Starts the Messenger connector satellite and runs until SIGTERM/SIGINT.
    /// </summary>
    public static async Task<int> Main()
    {
        MessengerConnectorOptions options;
        try
        {
            options = MessengerConnectorOptions.Load(static name => Environment.GetEnvironmentVariable(name));
        }
        catch (MessengerConfigurationException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }

        using ILoggerFactory loggerFactory = LoggerFactory.Create(static builder => builder.AddSimpleConsole());
        ILogger logger = loggerFactory.CreateLogger("Nx.Connector.Messenger");

        using CancellationTokenSource shutdown = new();
        using PosixSignalRegistration term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            shutdown.Cancel();
        });
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            shutdown.Cancel();
        };

        NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(options.ConnectionString);
        await using (dataSource.ConfigureAwait(false))
        {
            PostgresRuntimeRoleGuard.RuntimeRoleStatus roleStatus =
                await PostgresRuntimeRoleGuard.InspectAsync(dataSource, shutdown.Token).ConfigureAwait(false);
            if (roleStatus.IsPrivileged)
            {
                if (!PostgresRuntimeRoleGuard.IsDevelopment(options.Environment))
                {
                    logger.PrivilegedRoleRefused(roleStatus.RoleName, roleStatus.IsSuperuser, roleStatus.BypassesRowLevelSecurity);
                    return 78;
                }

                logger.PrivilegedRoleAllowedInDevelopment(roleStatus.RoleName, roleStatus.IsSuperuser, roleStatus.BypassesRowLevelSecurity);
            }

            PostgresChannelRegistryStore channelRegistry = new(dataSource);
            PostgresChannelAccountStore accounts = new(dataSource);
            PostgresOutboundJobStore outboundJobs = new(dataSource);
            PostgresNotificationListener listener = new(options.ConnectionString, errorObserver: MessengerConnectorSupervisor.CreateListenerErrorObserver(logger));

            // One long-lived client; the per-call deadline is the sender's, so the HttpClient itself never times out.
            using HttpClient http = new() { BaseAddress = new Uri(options.GraphBaseUrl), Timeout = Timeout.InfiniteTimeSpan };
            MessengerGraphClient graph = new(http, options.GraphVersion, logger);
            if (!ChaChaPageTokenProtector.TryCreate(options.PageTokenKey, out ChaChaPageTokenProtector? pageTokens))
            {
                logger.PageTokenKeyAbsent();
            }

            using ChaChaPageTokenProtector? pageTokensScope = pageTokens;
            // Inbound attachments are re-hosted here (never in Nx.Host or the Sidecar); without a bucket they degrade to placeholders.
            MessengerMediaOptions? mediaOptions;
            try
            {
                mediaOptions = MessengerMediaOptions.Load(static name => Environment.GetEnvironmentVariable(name));
            }
            catch (MessengerConfigurationException ex)
            {
                await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
                return 1;
            }

            if (mediaOptions is null)
            {
                logger.MediaNotConfigured();
            }

            S3MediaBlobStore? blobs = mediaOptions is null ? null : new S3MediaBlobStore(mediaOptions.ToS3Settings());
            using S3MediaBlobStore? blobsScope = blobs;
            MessengerOutboundSender sender = new(outboundJobs, accounts, graph, options, TimeProvider.System, logger, pageTokens, new PostgresMediaObjectStore(dataSource), blobs);
            MessengerOutboundDispatcher dispatcher = new(sender, logger);
            GuardedMediaDownloader? downloader = mediaOptions is null
                ? null
                : new GuardedMediaDownloader(mediaOptions.HostSuffixes, mediaOptions.MaxBytes, mediaOptions.DownloadTimeout, MediaSniffer.SniffContentType);
            using GuardedMediaDownloader? downloaderScope = downloader;
            MessengerMediaRehoster? rehoster = blobs is null || downloader is null
                ? null
                : new MessengerMediaRehoster(downloader, blobs, new PostgresMediaObjectStore(dataSource), TimeProvider.System, logger);
            using SemaphoreSlim mediaConcurrency = new(mediaOptions?.Concurrency ?? 1);
            PostgresInboundEventStore inboundEvents = new(dataSource);
            MessengerInboundMediaProcessor mediaProcessor = new(inboundEvents, new PostgresMessengerMediaEventStore(dataSource), accounts, rehoster, mediaConcurrency, logger);
            MessengerMediaDispatcher mediaDispatcher = new(mediaProcessor, logger);
            MessengerConnectorSupervisor supervisor = new(channelRegistry, accounts, listener, sender, dispatcher, mediaDispatcher, options.SweepInterval, TimeProvider.System, logger);

            logger.Started(options.Environment);
            await supervisor.RunAsync(shutdown.Token).ConfigureAwait(false);
        }

        logger.Stopped();
        return 0;
    }
}
