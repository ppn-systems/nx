// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Storage;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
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
            mapMessengerWebhook = ConfigureMessengerWebhook(
                builder.Services,
                options,
                startupLogFactory.CreateLogger("Nx.Sidecar"));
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
    /// Registers the Messenger webhook services when all three variables are set. No database access happens here: the
    /// connection pool is created lazily and the privileged-role check runs on the first signed request
    /// (<see cref="MessengerRoleGate"/>), so a database outage never crashes the Sidecar or disables the webhook for good.
    /// Returns <see langword="true"/> when the routes must be mapped; presign and <c>/healthz</c> never depend on it.
    /// </summary>
    internal static bool ConfigureMessengerWebhook(IServiceCollection services, SidecarOptions options, ILogger logger)
    {
        if (!options.HasMessengerWebhookConfigured)
        {
            logger.MessengerWebhookDisabled("not_configured");
            return false;
        }

#pragma warning disable CA2000 // Ownership moves to the DI container, which disposes it on shutdown.
        NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(options.PostgresConnectionString!);
#pragma warning restore CA2000
        bool isDevelopment = PostgresRuntimeRoleGuard.IsDevelopment(options.EnvironmentName);
        _ = services.AddSingleton<NpgsqlDataSource>(_ => dataSource);
        _ = services.AddSingleton<IInboundEventStore>(static sp => new PostgresInboundEventStore(sp.GetRequiredService<NpgsqlDataSource>()));
        _ = services.AddSingleton<IExternalChannelAccountResolver>(static sp => new PostgresExternalChannelAccountResolver(sp.GetRequiredService<NpgsqlDataSource>()));
        _ = services.AddSingleton<IMessengerWebhookProcessor, MessengerWebhookProcessor>();
        _ = services.AddSingleton<IMessengerRoleGate>(sp => new MessengerRoleGate(
            ct => PostgresRuntimeRoleGuard.InspectAsync(sp.GetRequiredService<NpgsqlDataSource>(), ct),
            isDevelopment,
            sp.GetRequiredService<ILogger<Program>>()));
        return true;
    }
}
