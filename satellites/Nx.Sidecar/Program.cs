// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Storage;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Storage;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Endpoints;
using Nx.Sidecar.Internal;
using Nx.Sidecar.Messenger;
using Nx.Sidecar.Serialization;
using Nx.Sidecar.Storage;

namespace Nx.Sidecar;

/// <summary>
/// Entry point for the Nx slim HTTP sidecar (FB Messenger webhook, S3 presign, and <c>/healthz</c>).
/// </summary>
public sealed class Program
{
    private Program()
    {
    }

    /// <summary>
    /// Starts the Nx HTTP sidecar.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    public static async Task Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
        _ = builder.Services.ConfigureHttpJsonOptions(o =>
            o.SerializerOptions.TypeInfoResolverChain.Insert(0, SidecarJsonContext.Default));

        ApplyPrivacyLogFilters(builder.Logging);

        SidecarOptions options = SidecarOptions.FromEnvironment();
        _ = builder.Services.AddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton(options);
        if (!string.IsNullOrWhiteSpace(options.StorageTicketSecret))
        {
            _ = builder.Services.AddSingleton<IStorageTicketSigner>(new HmacKeccakStorageTicketSigner(options.StorageTicketSecret));
        }

        if (options.HasS3Configured)
        {
            _ = builder.Services.AddSingleton<IObjectUrlPresigner>(static sp => new AwsS3ObjectUrlPresigner(sp.GetRequiredService<SidecarOptions>()));
        }

        bool mapMessengerWebhook;
        using (ILoggerFactory startupLogFactory = LoggerFactory.Create(static b => b.AddSimpleConsole()))
        {
            mapMessengerWebhook = await ConfigureMessengerWebhookAsync(
                builder.Services,
                options,
                startupLogFactory.CreateLogger("Nx.Sidecar")).ConfigureAwait(false);
        }

        WebApplication app = builder.Build();
        ILogger logger = app.Logger;

        if (!string.IsNullOrWhiteSpace(options.StorageTicketSecret))
        {
            string mode = options.HasS3Configured ? "S3-Presign" : (options.IsDevelopment ? "Dev-LocalFallback" : "Unconfigured");
            logger.SidecarStorageInitialized(mode);

            app.MapPresignEndpoints();
            if (options.IsDevelopment && !options.HasS3Configured)
            {
                app.MapLocalObjectStorageEndpoints();
            }
        }

        if (mapMessengerWebhook)
        {
            app.MapMessengerWebhookEndpoints();
        }

        _ = app.MapGet("/healthz", static () => Results.Ok("ok"));

        await app.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The framework request log prints the full query string, which would include the Meta <c>hub.verify_token</c>; keep that category at
    /// Warning so the token never reaches a log sink.
    /// </summary>
    internal static void ApplyPrivacyLogFilters(ILoggingBuilder logging)
        => _ = logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

    /// <summary>
    /// Registers the Messenger webhook services when it is fully configured and the database role is acceptable.
    /// Returns <see langword="true"/> when the routes must be mapped; presign and <c>/healthz</c> never depend on it.
    /// </summary>
    internal static async Task<bool> ConfigureMessengerWebhookAsync(IServiceCollection services, SidecarOptions options, ILogger logger)
    {
        if (!options.HasMessengerWebhookConfigured)
        {
            logger.MessengerWebhookDisabled("not_configured");
            return false;
        }

#pragma warning disable CA2000 // Ownership moves to the DI container below (or is disposed in the finally block).
        NpgsqlDataSource? dataSource = PostgresDataSourceFactory.Create(options.PostgresConnectionString!);
#pragma warning restore CA2000
        try
        {
            PostgresRuntimeRoleGuard.RuntimeRoleStatus roleStatus =
                await PostgresRuntimeRoleGuard.InspectAsync(dataSource).ConfigureAwait(false);
            if (roleStatus.IsPrivileged && !PostgresRuntimeRoleGuard.IsDevelopment(options.EnvironmentName))
            {
                logger.MessengerWebhookDisabled("privileged_database_role");
                return false;
            }

            // Factory registration: the container owns the data source and disposes it on shutdown.
            NpgsqlDataSource owned = dataSource;
            dataSource = null;
            _ = services.AddSingleton<NpgsqlDataSource>(_ => owned);
        }
        finally
        {
            if (dataSource is not null)
            {
                await dataSource.DisposeAsync().ConfigureAwait(false);
            }
        }

        _ = services.AddSingleton<IInboundEventStore>(static sp => new PostgresInboundEventStore(sp.GetRequiredService<NpgsqlDataSource>()));
        _ = services.AddSingleton<IExternalChannelAccountResolver>(static sp => new PostgresExternalChannelAccountResolver(sp.GetRequiredService<NpgsqlDataSource>()));
        _ = services.AddSingleton<IMessengerWebhookProcessor, MessengerWebhookProcessor>();
        return true;
    }
}
