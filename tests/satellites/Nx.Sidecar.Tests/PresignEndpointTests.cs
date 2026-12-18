// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Nx.Abstractions.Storage;
using Nx.Infrastructure.Storage;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Endpoints;
using Xunit;

namespace Nx.Sidecar.Tests;

public sealed class PresignEndpointTests
{
    private static async Task<(WebApplication App, HttpClient Client)> StartAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        _ = builder.Services.AddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton(new SidecarOptions { EnvironmentName = "Production", StorageTicketSecret = "test-secret" });
        _ = builder.Services.AddSingleton<IStorageTicketSigner>(new HmacKeccakStorageTicketSigner("test-secret"));

        WebApplication app = builder.Build();
        app.MapPresignEndpoints();
        await app.StartAsync().ConfigureAwait(false);

        string address = app.Urls.First();
        return (app, new HttpClient { BaseAddress = new Uri(address) });
    }

    [Fact]
    public async Task InvalidTicket_Returns401()
    {
        (WebApplication app, HttpClient client) = await StartAsync().ConfigureAwait(true);
        await using (app)
        using (client)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync("/storage/presign", new { ticket = "bogus" }).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task ProductionWithoutS3_Returns503()
    {
        (WebApplication app, HttpClient client) = await StartAsync().ConfigureAwait(true);
        await using (app)
        using (client)
        {
            HmacKeccakStorageTicketSigner signer = new("test-secret");
            string ticket = signer.Sign(new Nx.Domain.Storage.StoragePresignTicket
            {
                Method = "PUT",
                OrganizationId = Nx.Domain.Identifiers.OrganizationId.NewVersion7(),
                ObjectId = Nx.Domain.Identifiers.StorageObjectId.NewVersion7(),
                ObjectKey = "org/obj",
                ContentType = "image/png",
                SizeBytes = 1,
                ExpiresAtUnixMs = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds(),
            });

            using HttpResponseMessage response = await client.PostAsJsonAsync("/storage/presign", new { ticket }).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
    }
}
