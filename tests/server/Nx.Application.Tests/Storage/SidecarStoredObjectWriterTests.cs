// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

public sealed class SidecarStoredObjectWriterTests : IDisposable
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly StorageObjectId s_object = StorageObjectId.NewVersion7();
    private readonly HmacKeccakStorageTicketSigner _signer = new("unit-test-storage-secret-key-2026");
    private Recorder? _recorder;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero));

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Test-lifetime HttpClient.")]
    private SidecarStoredObjectWriter Create(Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        _recorder = new Recorder(handler);
        return new SidecarStoredObjectWriter(new HttpClient(_recorder), "http://sidecar:8080/", _signer, _time);
    }

    private static HttpResponseMessage PresignOk()
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"url\":\"http://object-storage:8333/obj\",\"method\":\"PUT\",\"expiresAtUnixMs\":1}", Encoding.UTF8, "application/json"),
        };

    [Fact]
    public async Task Put_SignsPutTicketWithSizeAndZipContentType()
    {
        SidecarStoredObjectWriter writer = this.Create(r => r.Method == HttpMethod.Post ? PresignOk() : new HttpResponseMessage(HttpStatusCode.OK));
        using MemoryStream content = new([1, 2, 3, 4, 5]);

        bool ok = await writer.PutAsync(s_organization, s_object, "organization/data-exports/obj", "application/zip", content, 5, CancellationToken.None).ConfigureAwait(true);

        Assert.True(ok);
        string ticketJson = _recorder!.PostBodies.Last();
        string encoded = System.Text.Json.JsonElement.Parse(ticketJson).GetProperty("ticket").GetString()!;
        Assert.True(_signer.TryVerify(encoded, _time.GetUtcNow(), out StoragePresignTicket? ticket));
        Assert.Equal("PUT", ticket!.Method);
        Assert.Equal(5, ticket.SizeBytes);
        Assert.Equal("application/zip", ticket.ContentType);
        Assert.Equal("organization/data-exports/obj", ticket.ObjectKey);
        Assert.Equal(HttpMethod.Put, _recorder!.Requests.Last().Method);
    }

    [Fact]
    public async Task Put_NonSuccess_ReturnsFalse()
    {
        SidecarStoredObjectWriter writer = this.Create(r => r.Method == HttpMethod.Post ? PresignOk() : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using MemoryStream content = new([1]);

        Assert.False(await writer.PutAsync(s_organization, s_object, "k", "application/zip", content, 1, CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task Put_PresignRejected_ReturnsFalse()
    {
        SidecarStoredObjectWriter writer = this.Create(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using MemoryStream content = new([1]);

        Assert.False(await writer.PutAsync(s_organization, s_object, "k", "application/zip", content, 1, CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task PresignDownload_SignsGetTicket_AndReturnsUrl()
    {
        SidecarStoredObjectWriter writer = this.Create(_ => PresignOk());

        string? url = await writer.PresignDownloadAsync(s_organization, s_object, "k", "application/zip", 9, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("http://object-storage:8333/obj", url);
        string encoded = System.Text.Json.JsonElement.Parse(_recorder!.PostBodies.Single()).GetProperty("ticket").GetString()!;
        Assert.True(_signer.TryVerify(encoded, _time.GetUtcNow(), out StoragePresignTicket? ticket));
        Assert.Equal("GET", ticket!.Method);
    }

    private StoragePresignTicket Verified(string postBody)
    {
        string encoded = System.Text.Json.JsonElement.Parse(postBody).GetProperty("ticket").GetString()!;
        Assert.True(_signer.TryVerify(encoded, _time.GetUtcNow(), out StoragePresignTicket? ticket));
        return ticket!;
    }

    private static HttpResponseMessage Json(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Put_SendsTheHeadersTheSidecarNames()
    {
        SidecarStoredObjectWriter writer = this.Create(r => r.Method == HttpMethod.Post
            ? Json("{\"url\":\"http://object-storage:8333/obj\",\"method\":\"PUT\",\"expiresAtUnixMs\":1,\"headers\":{\"If-None-Match\":\"*\",\"x-test\":\"1\"}}")
            : new HttpResponseMessage(HttpStatusCode.OK));
        using MemoryStream content = new([1]);

        Assert.True(await writer.PutAsync(s_organization, s_object, "k", "application/zip", content, 1, CancellationToken.None).ConfigureAwait(true));

        HttpRequestMessage put = _recorder!.Requests.Single(r => r.Method == HttpMethod.Put);
        Assert.Equal("*", put.Headers.IfNoneMatch.Single().Tag);
        Assert.Equal("1", put.Headers.GetValues("x-test").Single());
    }

    [Fact]
    public async Task Put_DeletesWhatAnEarlierAttemptLeft_BeforeItWrites()
    {
        SidecarStoredObjectWriter writer = this.Create(r => r.Method == HttpMethod.Post ? PresignOk() : new HttpResponseMessage(HttpStatusCode.OK));
        using MemoryStream content = new([1]);

        Assert.True(await writer.PutAsync(s_organization, s_object, "organization/export", "application/zip", content, 1, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(["POST", "DELETE", "POST", "PUT"], _recorder!.Requests.Select(r => r.Method.Method));
        Assert.Equal(["DELETE", "PUT"], _recorder.PostBodies.Select(b => this.Verified(b).Method));
        Assert.All(_recorder.PostBodies, b => Assert.Equal("organization/export", this.Verified(b).ObjectKey));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_ADeleteThatFails_StillWrites_AndTheStoreDecides(bool keyIsFree)
    {
        SidecarStoredObjectWriter writer = this.Create(r => r.Method == HttpMethod.Post ? PresignOk()
            : r.Method == HttpMethod.Delete ? throw new HttpRequestException("no answer")
            : new HttpResponseMessage(keyIsFree ? HttpStatusCode.OK : HttpStatusCode.PreconditionFailed));
        using MemoryStream content = new([1]);

        Assert.Equal(keyIsFree, await writer.PutAsync(s_organization, s_object, "k", "application/zip", content, 1, CancellationToken.None).ConfigureAwait(true));
    }

    // A link ends with its ticket, and the export download is announced with the full ticket lifetime.
    [Fact]
    public async Task PresignDownload_TheTicketLastsAsLongAsTheDownloadIsAnnounced()
    {
        SidecarStoredObjectWriter writer = this.Create(_ => PresignOk());

        _ = await writer.PresignDownloadAsync(s_organization, s_object, "k", "application/zip", 9, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(
            (_time.GetUtcNow() + TimeSpan.FromMinutes(5)).ToUnixTimeMilliseconds(),
            this.Verified(_recorder!.PostBodies.Single()).ExpiresAtUnixMs);
    }

    [Fact]
    public async Task UnavailableWriter_NeverStoresOrPresigns()
    {
        UnavailableStoredObjectWriter writer = new();
        using MemoryStream content = new([1]);

        Assert.False(await writer.PutAsync(s_organization, s_object, "k", "application/zip", content, 1, CancellationToken.None).ConfigureAwait(true));
        Assert.Null(await writer.PresignDownloadAsync(s_organization, s_object, "k", "application/zip", 1, CancellationToken.None).ConfigureAwait(true));
    }

    public void Dispose() => _recorder?.Dispose();

    private sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public System.Collections.Generic.List<string> PostBodies { get; } = [];

        public System.Collections.Generic.List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null && request.Method == HttpMethod.Post)
            {
                this.PostBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            }

            this.Requests.Add(request);
            return respond(request);
        }
    }
}
