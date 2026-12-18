// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Storage;
using Nx.Infrastructure.Storage;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Endpoints;
using Nx.Sidecar.Internal;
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
    public static void Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
        _ = builder.Services.ConfigureHttpJsonOptions(o =>
            o.SerializerOptions.TypeInfoResolverChain.Insert(0, SidecarJsonContext.Default));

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

        _ = app.MapGet("/healthz", static () => Results.Ok("ok"));

        app.Run();
    }
}
