// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Domain.Push;
using Nx.FCM.Configuration;
using Nx.FCM.Delivery;
using Nx.FCM.Internal;
using Nx.FCM.Providers;
using Nx.FCM.Providers.Apns;
using Nx.FCM.Providers.Fcm;
using Nx.FCM.Providers.Wns;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Push;

namespace Nx.FCM;

/// <summary>
/// Entry point for the Nx push satellite. Drains <c>notification_outbox</c> from PostgreSQL (LISTEN/NOTIFY + sweep)
/// and delivers privacy-preserving pushes through FCM, APNs, and WNS. Makes outbound HTTPS calls only.
/// </summary>
public static class Program
{
    private const int MaxParallelSends = 8;

    /// <summary>Runs the satellite until SIGTERM / SIGINT.</summary>
    public static async Task<int> Main()
    {
        using ILoggerFactory loggerFactory = LoggerFactory.Create(static builder => builder.AddSimpleConsole(static o => o.SingleLine = true));
        ILogger logger = loggerFactory.CreateLogger("Nx.FCM");

        PushOptions options;
        try
        {
            options = PushOptions.Read(static name => Environment.GetEnvironmentVariable(name));
        }
        catch (InvalidOperationException ex)
        {
            logger.ConfigurationError(ex.Message);
            return 2;
        }

        using CancellationTokenSource cts = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        // Cancel: otherwise the runtime ends the process before the worker has stopped by itself (exit code 143 behind an init process).
        using PosixSignalRegistration sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            cts.Cancel();
        });

        List<IDisposable> disposables = [];
        try
        {
            Dictionary<PushProvider, IPushSender> senders = BuildSenders(options, logger, disposables);
            bool fcmOn = senders.ContainsKey(PushProvider.Fcm);
            bool apnsOn = senders.ContainsKey(PushProvider.Apns);
            bool wnsOn = senders.ContainsKey(PushProvider.Wns);
            logger.PushProvidersEnabled(fcmOn, apnsOn, wnsOn);
            if (senders.Count == 0)
            {
                logger.AllProvidersDisabled();
            }

            using NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(options.PostgresConnectionString);
            PostgresRuntimeRoleGuard.RuntimeRoleStatus roleStatus =
                await PostgresRuntimeRoleGuard.InspectAsync(dataSource, cts.Token).ConfigureAwait(false);
            if (roleStatus.IsPrivileged)
            {
                if (!PostgresRuntimeRoleGuard.IsDevelopment(Environment.GetEnvironmentVariable("NX_ENVIRONMENT")))
                {
                    logger.PrivilegedRoleRefused(roleStatus.RoleName, roleStatus.IsSuperuser, roleStatus.BypassesRowLevelSecurity);
                    return 78;
                }

                logger.PrivilegedRoleAllowedInDevelopment(roleStatus.RoleName, roleStatus.IsSuperuser, roleStatus.BypassesRowLevelSecurity);
            }

            PostgresPushDeliveryStore store = new(dataSource);
            PostgresOrganizationDirectory organizations = new(dataSource);
            PostgresNotificationListener listener = new(
                options.PostgresConnectionString,
                errorObserver: ex => logger.ListenerError(ex.GetType().Name));

            using SemaphoreSlim sendGate = new(MaxParallelSends, MaxParallelSends);
            PushDispatcher dispatcher = new(senders, sendGate, TimeProvider.System, logger);
            PushWorker worker = new(store, organizations, listener, dispatcher, TimeProvider.System, logger);

            logger.Started();
            await worker.RunAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Graceful shutdown.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never log ex.Message. A non-zero exit lets the supervisor (restart: unless-stopped) restart the worker.
            string exceptionType = ex.GetType().Name;
            logger.PushWorkerStoppedUnexpectedly(exceptionType);
            return 1;
        }
        finally
        {
            foreach (IDisposable disposable in disposables)
            {
                disposable.Dispose();
            }
        }

        logger.Stopped();
        return 0;
    }

    private static Dictionary<PushProvider, IPushSender> BuildSenders(PushOptions options, ILogger logger, List<IDisposable> disposables)
    {
        Dictionary<PushProvider, IPushSender> senders = [];

        if (options.FcmEnabled)
        {
            try
            {
                HttpClient http = ProviderHttp.CreateClient();
                disposables.Add(http);
                GoogleServiceAccountKey key = GoogleServiceAccountKey.FromBase64(options.FcmServiceAccountJsonBase64!);
                senders[PushProvider.Fcm] = new FcmSender(http, new GoogleServiceAccountTokenSource(http, key), options.FcmProjectId!, TimeProvider.System);
            }
            catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or ArgumentException)
            {
                logger.FcmConfigurationInvalid(ex.GetType().Name);
            }
        }

        if (options.ApnsEnabled)
        {
            try
            {
                HttpClient http = ProviderHttp.CreateClient(http2: true);
                disposables.Add(http);
                ApnsTokenSource jwt = new(options.ApnsKeyP8Base64!, options.ApnsKeyId!, options.ApnsTeamId!);
                disposables.Add(jwt);
                senders[PushProvider.Apns] = new ApnsSender(http, jwt, options.ApnsBundleId!, options.ApnsUseSandbox, TimeProvider.System);
            }
            catch (Exception ex) when (ex is FormatException or System.Security.Cryptography.CryptographicException or ArgumentException)
            {
                logger.ApnsConfigurationInvalid(ex.GetType().Name);
            }
        }

        if (options.WnsEnabled)
        {
            HttpClient http = ProviderHttp.CreateClient();
            disposables.Add(http);
            senders[PushProvider.Wns] = new WnsSender(http, new WnsTokenSource(http, options.WnsClientId!, options.WnsClientSecret!));
        }

        return senders;
    }
}
