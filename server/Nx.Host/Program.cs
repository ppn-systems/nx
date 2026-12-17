// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Oidc;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Host.Configuration;
using Nx.Infrastructure.Identifiers;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Oidc;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Security;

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
        HostOptions options = HostOptions.FromEnvironment();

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
            HostRuntime runtime = Startup.BuildHost(options, logger);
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
            Pbkdf2PasswordHasher passwordHasher = new();

            if (!string.IsNullOrWhiteSpace(options.BootstrapOrganizationSlug)
                && !string.IsNullOrWhiteSpace(options.BootstrapOwnerEmail)
                && !string.IsNullOrWhiteSpace(options.BootstrapOwnerPassword))
            {
                ServerBootstrapService bootstrapper = new(store, passwordHasher, idGenerator, TimeProvider.System);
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

            using HttpClient httpClient = new();
            OidcVerifierOptions oidcOptions = new();
            using HttpJwksProvider jwksProvider = new(httpClient, oidcOptions, TimeProvider.System);

            IOidcTokenVerifier oidcVerifier;
            if (options.UseSandboxAuth)
            {
                oidcVerifier = new SandboxOidcVerifier(options.EnvironmentName);
            }
            else
            {
                HttpOidcCodeExchanger codeExchanger = new(httpClient, oidcOptions);
                oidcVerifier = new OidcJwtVerifier(jwksProvider, oidcOptions, codeExchanger, TimeProvider.System);
            }

            HostRuntime runtime = Startup.BuildHost(
                options,
                logger,
                realtime =>
                {
                    OrganizationRbacService rbacService = new(store, realtime, idGenerator, TimeProvider.System);
                    IdentitySessionService service = new(
                        store,
                        oidcVerifier,
                        passwordHasher,
                        nonceStore,
                        rbacService,
                        realtime,
                        idGenerator,
                        TimeProvider.System,
                        loggerFactory.CreateLogger<IdentitySessionService>());
                    return (service, rbacService, nonceStore.ClearConnection);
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
        HostRuntime runtime,
        HostOptions options,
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
