// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Application.Identity.Sessions;
using Nx.Domain.Identity.DataSubjects;
using Nx.Handlers.Session;
using Nx.Host.Configuration;
using Nx.Host.Internal;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;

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
                if (!options.IsDevelopment)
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
                realtime => ComposeServices(
                    realtime,
                    options,
                    stores,
                    storage,
                    pageTokenProtector,
                    proxyProtector,
                    staffProtector,
                    serverCountry,
                    authThrottle,
                    dataSubjectSettings,
                    loggerFactory,
                    logger),
                audienceResolver: stores.Audience);

            await using (runtime.ConfigureAwait(false))
            {
                using HostWorkers workers = HostWorkers.Start(
                    options, loggerFactory, dataSource, stores, storage, runtime, dataSubjectSettings, cts.Token);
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

    /// <summary>
    /// Builds the services of every area from the stores, in the order identity, chat, storage, omnichannel. Nothing here
    /// connects to the database.
    /// </summary>
    internal static HostServices ComposeServices(
        HostRealtime realtime,
        HostOptions options,
        PostgresStores stores,
        StorageServices storage,
        IPageTokenProtector? pageTokens,
        IProxyCredentialProtector? proxyProtector,
        IStaffValueProtector? staffProtector,
        string serverCountry,
        ConnectionAuthThrottle authThrottle,
        DataSubjectSettings dataSubjectSettings,
        ILoggerFactory loggerFactory,
        ILogger logger)
    {
        OpenSessionConnections openSessions = new(realtime.Registry);
        IdentityServices identity = IdentityComposition.CreateIdentityServices(stores, authThrottle, realtime.Publisher, loggerFactory, openSessions);
        HostServices services = new() { Identity = identity };
        services = IdentityComposition.Compose(
            services, realtime, options, stores, storage, staffProtector, dataSubjectSettings, openSessions, loggerFactory, logger);
        services = ChatComposition.Compose(services, realtime, stores, loggerFactory);
        services = StorageComposition.Compose(services, realtime, stores, storage, identity.PermissionResolver, loggerFactory);
        return OmnichannelComposition.Compose(
            services, realtime, options, stores, pageTokens, proxyProtector, serverCountry, identity.PermissionResolver, loggerFactory);
    }
}
