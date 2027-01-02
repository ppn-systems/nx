// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Internal;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;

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
            // "docker stop" sends SIGTERM, which .NET does not handle by itself. Cancelling makes the server end the
            // running statement and roll back; a process that only dies leaves it running, with its locks.
            using PosixSignalRegistration sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                cts.Cancel();
            });
            Environment.ExitCode = await RunMigrateOnlyAsync(options, logger, cts.Token).ConfigureAwait(false);
            return;
        }

        if (!HostPreflight.TryPass(options, logger))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(options.PostgresConnectionString))
        {
            HostRuntime runtime = Startup.BuildHost(options, logger, static _ => new HostServices());
            await using (runtime.ConfigureAwait(false))
            {
                await RunRuntimeAsync(runtime, options, logger, cts.Token).ConfigureAwait(false);
            }

            return;
        }

        await PostgresHost.RunAsync(options, loggerFactory, logger, cts).ConfigureAwait(false);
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
        catch (OperationCanceledException ex)
        {
            // What an operator needs before raising the limit: the slow script, or another runner that holds the lock.
            string script = ex is MigrationCancelledException cancelled
                ? cancelled.ScriptName ?? "none, waiting for the migration lock"
                : "none";
            logger.MigrationCancelled(script);
            return 1;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogMigrationFailure(logger, ex);
            return 1;
        }

        logger.MigrationsAppliedExiting();
        return 0;
    }

    // Types and the SQLSTATE only: the text of an error and the SQL can hold data.
    internal static void LogMigrationFailure(ILogger logger, Exception failure)
    {
        MigrationFailedException? scriptFailure = failure as MigrationFailedException;
        Exception first = scriptFailure?.InnerException ?? failure;
        string script = scriptFailure?.ScriptName ?? "none";
        string exceptionType = first.GetType().Name;
        string innerExceptionType = first.InnerException?.GetType().Name ?? "none";
        string sqlState = (first as PostgresException)?.SqlState ?? "none";
        if (scriptFailure?.LockWaitedFor is { } waitedFor)
        {
            logger.MigrationGaveUpOnLock(script, waitedFor, sqlState);
            return;
        }

        logger.MigrationFailed(script, exceptionType, innerExceptionType, sqlState);
    }

    internal static async Task RunRuntimeAsync(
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
