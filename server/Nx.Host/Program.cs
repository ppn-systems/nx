// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Oidc;
using Nx.Abstractions.Registry;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Host.Configuration;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Oidc;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Registry;

namespace Nx.Host;

/// <summary>
/// Entry point for the Nx Nalix realtime server host.
/// </summary>
public static partial class Program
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
        NxHostOptions options = NxHostOptions.FromEnvironment();

        if (options.UseSandboxAuth
            && !string.Equals(options.EnvironmentName, "Development", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("NX_USE_SANDBOX_AUTH is strictly forbidden outside NX_ENVIRONMENT=Development.");
        }

        using CancellationTokenSource cts = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        if (string.IsNullOrWhiteSpace(options.PostgresConnectionString))
        {
            NxHostRuntime runtime = Startup.BuildHost(options, logger);
            await using (runtime.ConfigureAwait(false))
            {
                await RunRuntimeAsync(runtime, options, logger, cts.Token).ConfigureAwait(false);
            }

            return;
        }

        NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(options.PostgresConnectionString);
        await using (dataSource.ConfigureAwait(false))
        {
            if (options.AutoMigrate)
            {
                await SqlMigrationRunner.MigrateAsync(dataSource, cts.Token).ConfigureAwait(false);
            }

            PostgresIdentityStore store = new(dataSource);
            PostgresChatStore chatStore = new(dataSource);
            ConnectionNonceStore nonceStore = new(TimeProvider.System);
            UuidV7IdGenerator idGenerator = new();

            using HttpClient httpClient = new();
            OidcVerifierOptions oidcOptions = new();
            using HttpJwksProvider jwksProvider = new(httpClient, oidcOptions, TimeProvider.System);

            IOidcTokenVerifier oidcVerifier;
            ITenantRegistry rawRegistry;
            if (options.UseSandboxAuth)
            {
                oidcVerifier = new SandboxOidcVerifier(options.EnvironmentName);
                rawRegistry = new InMemoryTenantRegistry(options.EnvironmentName, TimeProvider.System);
            }
            else
            {
                HttpOidcCodeExchanger codeExchanger = new(httpClient, oidcOptions);
                oidcVerifier = new OidcJwtVerifier(jwksProvider, oidcOptions, codeExchanger, TimeProvider.System);
                rawRegistry = new UnconfiguredTenantRegistry();
            }

            CachingTenantRegistryDecorator tenantRegistry = new(rawRegistry, TimeProvider.System);

            NxHostRuntime runtime = Startup.BuildHost(
                options,
                logger,
                realtime =>
                {
                    IdentitySessionService service = new(
                        store,
                        oidcVerifier,
                        tenantRegistry,
                        nonceStore,
                        realtime,
                        idGenerator,
                        TimeProvider.System,
                        loggerFactory.CreateLogger<IdentitySessionService>(),
                        options.ServerId);
                    return (service, nonceStore.ClearConnection);
                },
                chatFactory: realtime => new ChatRoomService(
                    chatStore,
                    store,
                    realtime,
                    idGenerator,
                    TimeProvider.System,
                    loggerFactory.CreateLogger<ChatRoomService>()));

            await using (runtime.ConfigureAwait(false))
            {
                await RunRuntimeAsync(runtime, options, logger, cts.Token).ConfigureAwait(false);
            }
        }
    }

    private static async Task RunRuntimeAsync(
        NxHostRuntime runtime,
        NxHostOptions options,
        ILogger logger,
        CancellationToken ct)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            string publicKeyHex = Startup.GetServerPublicKeyHex();
            LogStarting(logger, options.WebSocketHost, options.WebSocketPort, options.WebSocketPath, publicKeyHex);
        }

        await runtime.Application.RunAsync(ct).ConfigureAwait(false);
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Nx.Host listening on ws://{Host}:{Port}{Path} (ServerPublicKeyHex={PublicKeyHex})")]
    private static partial void LogStarting(ILogger logger, string host, ushort port, string path, string publicKeyHex);
}
