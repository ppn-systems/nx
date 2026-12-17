// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Nx.Contracts.Common.Discovery;
using Nx.Sidecar.Configuration;

namespace Nx.Sidecar;

/// <summary>
/// Entry point for the Nx slim HTTP sidecar (FB Messenger webhook, file presign, and server discovery).
/// </summary>
public static class Program
{
    /// <summary>
    /// Starts the Nx HTTP sidecar.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    public static void Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, ServerDiscoveryJsonContext.Default));

        SidecarDiscoveryOptions discoveryOptions = SidecarDiscoveryOptions.FromConfiguration(builder.Configuration);

        WebApplication app = builder.Build();

        _ = app.MapGet("/healthz", static () => Results.Ok("ok"));
        _ = app.MapGet("/.well-known/nx-chat", () =>
            discoveryOptions.TryBuildDocument(out ServerDiscoveryDocument? document) && document is not null
                ? Results.Json(document, ServerDiscoveryJsonContext.Default.ServerDiscoveryDocument)
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));

        app.Run();
    }
}
