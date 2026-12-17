// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Nx.Sidecar;

/// <summary>
/// Entry point for the Nx slim HTTP sidecar (FB Messenger webhook and file presign).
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
        WebApplication app = builder.Build();

        _ = app.MapGet("/healthz", static () => Results.Ok("ok"));

        app.Run();
    }
}
