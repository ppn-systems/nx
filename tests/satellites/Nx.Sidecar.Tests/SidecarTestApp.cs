// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Nx.Abstractions.Storage;
using Nx.Infrastructure.Storage;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Endpoints;
using Nx.Sidecar.Storage;

namespace Nx.Sidecar.Tests;

/// <summary>
/// The Sidecar's storage endpoints on a real port: with a presigner, or without one as the development store, which also
/// takes and serves the bytes.
/// </summary>
internal sealed class SidecarTestApp : IAsyncDisposable
{
    public const string Secret = "test-secret";

    private readonly WebApplication _app;

    private SidecarTestApp(WebApplication app, string directory)
    {
        _app = app;
        this.Directory = directory;
        this.Client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    }

    public HttpClient Client { get; }

    /// <summary>Where the development store keeps its files.</summary>
    public string Directory { get; }

    public static HmacKeccakStorageTicketSigner Signer() => new(Secret);

    public static async Task<SidecarTestApp> StartAsync(IObjectUrlPresigner? presigner = null, TimeProvider? time = null)
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-sidecar-" + Guid.NewGuid().ToString("N"));
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        _ = builder.Services.ConfigureHttpJsonOptions(o =>
            o.SerializerOptions.TypeInfoResolverChain.Insert(0, Nx.Sidecar.Serialization.SidecarJsonContext.Default));
        _ = builder.Services.AddSingleton(time ?? TimeProvider.System);
        _ = builder.Services.AddSingleton(new SidecarOptions
        {
            EnvironmentName = presigner is null ? "Development" : "Production",
            StorageTicketSecret = Secret,
            LocalStorageDir = directory,
        });
        _ = builder.Services.AddSingleton<IStorageTicketSigner>(Signer());
        if (presigner is not null)
        {
            _ = builder.Services.AddSingleton(presigner);
        }

        WebApplication app = builder.Build();
        app.MapPresignEndpoints();
        if (presigner is null)
        {
            app.MapLocalObjectStorageEndpoints();
        }

        await app.StartAsync().ConfigureAwait(false);
        return new SidecarTestApp(app, directory);
    }

    /// <summary>The Host's writer of generated files, pointed at this Sidecar.</summary>
    public SidecarStoredObjectWriter Writer(HttpClient http)
        => new(http, this.Client.BaseAddress!.ToString(), Signer(), TimeProvider.System);

    public async ValueTask DisposeAsync()
    {
        this.Client.Dispose();
        await _app.DisposeAsync().ConfigureAwait(false);
        if (System.IO.Directory.Exists(this.Directory))
        {
            System.IO.Directory.Delete(this.Directory, recursive: true);
        }
    }
}
