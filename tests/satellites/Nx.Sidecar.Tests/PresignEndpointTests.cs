// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Nx.Domain.Storage;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Nx.Abstractions.Storage;
using Nx.Infrastructure.Storage;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Endpoints;
using Nx.Sidecar.Storage;
using Xunit;

namespace Nx.Sidecar.Tests;

public sealed class PresignEndpointTests
{
    private static async Task<(WebApplication App, HttpClient Client)> StartAsync(IObjectUrlPresigner? presigner = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        _ = builder.Services.ConfigureHttpJsonOptions(o =>
            o.SerializerOptions.TypeInfoResolverChain.Insert(0, Nx.Sidecar.Serialization.SidecarJsonContext.Default));
        _ = builder.Services.AddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton(new SidecarOptions { EnvironmentName = "Production", StorageTicketSecret = "test-secret" });
        _ = builder.Services.AddSingleton<IStorageTicketSigner>(new HmacKeccakStorageTicketSigner("test-secret"));

        if (presigner is not null)
        {
            _ = builder.Services.AddSingleton(presigner);
        }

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
                ObjectKey = "organization/obj",
                ContentType = "image/png",
                SizeBytes = 1,
                ExpiresAtUnixMs = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds(),
            });

            using HttpResponseMessage response = await client.PostAsJsonAsync("/storage/presign", new { ticket }).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
    }

    private sealed class FakePresigner : IObjectUrlPresigner
    {
        public string CreatePresignedUrl(StoragePresignTicket ticket, DateTimeOffset nowUtc, TimeSpan lifetime)
            => $"https://files.example.test/{ticket.Method}/{ticket.ObjectKey}";
    }

    private static string SignTicket(string method, string contentType = "text/plain")
        => new HmacKeccakStorageTicketSigner("test-secret").Sign(new StoragePresignTicket
        {
            Method = method,
            OrganizationId = Nx.Domain.Identifiers.OrganizationId.NewVersion7(),
            ObjectId = Nx.Domain.Identifiers.StorageObjectId.NewVersion7(),
            ObjectKey = "organization/obj",
            ContentType = contentType,
            SizeBytes = 5,
            ExpiresAtUnixMs = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds(),
        });

    private static async Task<JsonElement> PresignAsync(HttpClient client, string ticket, HttpStatusCode expected)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync("/storage/presign", new { ticket }).ConfigureAwait(false);
        Assert.Equal(expected, response.StatusCode);
        if (expected != HttpStatusCode.OK)
        {
            return default;
        }

        string raw = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task PutTicket_ResponseCarriesTicketContentType()
    {
        (WebApplication app, HttpClient client) = await StartAsync(new FakePresigner()).ConfigureAwait(true);
        await using (app)
        using (client)
        {
            JsonElement body = await PresignAsync(client, SignTicket("PUT", "text/plain"), HttpStatusCode.OK).ConfigureAwait(true);
            Assert.Equal("text/plain", body.GetProperty("contentType").GetString());
        }
    }

    [Fact]
    public async Task GetTicket_ResponseOmitsContentType()
    {
        (WebApplication app, HttpClient client) = await StartAsync(new FakePresigner()).ConfigureAwait(true);
        await using (app)
        using (client)
        {
            JsonElement body = await PresignAsync(client, SignTicket("GET"), HttpStatusCode.OK).ConfigureAwait(true);
            Assert.False(body.TryGetProperty("contentType", out JsonElement value), $"contentType present: {body.GetRawText()}");
        }
    }

    [Fact]
    public async Task HeadTicketFromHost_IsAccepted()
    {
        (WebApplication app, HttpClient client) = await StartAsync(new FakePresigner()).ConfigureAwait(true);
        await using (app)
        using (client)
        {
            JsonElement head = await PresignAsync(client, SignTicket("HEAD"), HttpStatusCode.OK).ConfigureAwait(true);
            Assert.Equal("HEAD", head.GetProperty("method").GetString());
            JsonElement delete = await PresignAsync(client, SignTicket("DELETE"), HttpStatusCode.OK).ConfigureAwait(true);
            Assert.Equal("DELETE", delete.GetProperty("method").GetString());
        }
    }

    [Fact]
    public async Task UnsignedOrPatchTicket_Returns401()
    {
        (WebApplication app, HttpClient client) = await StartAsync(new FakePresigner()).ConfigureAwait(true);
        await using (app)
        using (client)
        {
            _ = await PresignAsync(client, "unsigned.ticket", HttpStatusCode.Unauthorized).ConfigureAwait(true);
            _ = await PresignAsync(client, SignTicket("PATCH"), HttpStatusCode.Unauthorized).ConfigureAwait(true);
        }
    }
}
