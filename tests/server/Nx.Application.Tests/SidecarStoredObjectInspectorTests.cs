// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Xunit;

namespace Nx.Application.Tests;

public sealed class SidecarStoredObjectInspectorTests
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly StorageObjectId s_object = StorageObjectId.NewVersion7();
    private readonly HmacKeccakStorageTicketSigner _signer = new("unit-test-storage-secret-key-2026");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero));

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Test-lifetime HttpClient.")]
    private SidecarStoredObjectInspector Create(Func<HttpRequestMessage, HttpResponseMessage> handler, out RecordingHandler recorder)
    {
        recorder = new RecordingHandler(handler);
        return new SidecarStoredObjectInspector(new HttpClient(recorder), "http://sidecar:8080/", _signer, _time);
    }

    private static HttpResponseMessage PresignOk(string method)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent($"{{\"url\":\"http://object-storage:8333/{method}/obj\",\"method\":\"{method}\",\"expiresAtUnixMs\":1}}", Encoding.UTF8, "application/json"),
        };

    [Fact]
    public void Signer_RoundTripsHeadAndDelete()
    {
        foreach (string method in new[] { "HEAD", "DELETE" })
        {
            string encoded = this._signer.Sign(this.NewTicket(method));
            Assert.True(this._signer.TryVerify(encoded, this._time.GetUtcNow(), out StoragePresignTicket? ticket));
            Assert.Equal(method, ticket!.Method);
        }
    }

    [Fact]
    public void Signer_RejectsPatch()
    {
        string encoded = this._signer.Sign(this.NewTicket("PATCH"));
        Assert.False(this._signer.TryVerify(encoded, this._time.GetUtcNow(), out _));
    }

    [Fact]
    public void Signer_MalformedBase64_ReturnsFalseInsteadOfThrowing()
        => Assert.False(this._signer.TryVerify("unsigned.ticket", this._time.GetUtcNow(), out _));

    [Fact]
    public async Task Head_Found_ReturnsSizeAndContentType()
    {
        SidecarStoredObjectInspector inspector = this.Create(
            r => r.Method == HttpMethod.Post
                ? PresignOk("HEAD")
                : HeadResponse(HttpStatusCode.OK, 42, "text/plain"),
            out _);

        StoredObjectProbe probe = await inspector.HeadAsync(s_organization, s_object, "organization/key", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(StoredObjectProbeStatus.Found, probe.Status);
        Assert.Equal(42, probe.SizeBytes);
        Assert.Equal("text/plain", probe.ContentType);
    }

    [Fact]
    public async Task Head_404_ReturnsMissing()
    {
        SidecarStoredObjectInspector inspector = this.Create(
            r => r.Method == HttpMethod.Post ? PresignOk("HEAD") : new HttpResponseMessage(HttpStatusCode.NotFound),
            out _);

        StoredObjectProbe probe = await inspector.HeadAsync(s_organization, s_object, "organization/key", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(StoredObjectProbeStatus.Missing, probe.Status);
    }

    [Fact]
    public async Task Head_PresignFails_ReturnsUnavailable()
    {
        SidecarStoredObjectInspector inspector = this.Create(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), out _);

        StoredObjectProbe probe = await inspector.HeadAsync(s_organization, s_object, "organization/key", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(StoredObjectProbeStatus.Unavailable, probe.Status);
    }

    [Fact]
    public async Task Delete_204AndMissing_BothTrue()
    {
        foreach (HttpStatusCode code in new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound })
        {
            SidecarStoredObjectInspector inspector = this.Create(
                r => r.Method == HttpMethod.Post ? PresignOk("DELETE") : new HttpResponseMessage(code),
                out _);

            Assert.True(await inspector.DeleteAsync(s_organization, s_object, "organization/key", CancellationToken.None).ConfigureAwait(true));
        }

        SidecarStoredObjectInspector failing = this.Create(
            r => r.Method == HttpMethod.Post ? PresignOk("DELETE") : new HttpResponseMessage(HttpStatusCode.InternalServerError),
            out _);
        Assert.False(await failing.DeleteAsync(s_organization, s_object, "organization/key", CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Test-lifetime handler.")]
    public async Task PresignRequest_CarriesHeadTicketForTheKey()
    {
        SidecarStoredObjectInspector inspector = this.Create(
            r => r.Method == HttpMethod.Post ? PresignOk("HEAD") : new HttpResponseMessage(HttpStatusCode.NotFound),
            out RecordingHandler recorder);

        _ = await inspector.HeadAsync(s_organization, s_object, "organization/the-key", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("http://sidecar:8080/storage/presign", recorder.Bodies.Keys.First().ToString());
        string body = recorder.Bodies.Values.First();
        using JsonDocument doc = JsonDocument.Parse(body);
        Assert.True(this._signer.TryVerify(doc.RootElement.GetProperty("ticket").GetString(), this._time.GetUtcNow(), out StoragePresignTicket? ticket));
        Assert.Equal("HEAD", ticket!.Method);
        Assert.Equal("organization/the-key", ticket.ObjectKey);
        Assert.Equal(s_organization, ticket.OrganizationId);
        Assert.Equal(s_object, ticket.ObjectId);
    }

    private static HttpResponseMessage HeadResponse(HttpStatusCode code, long length, string contentType)
    {
        HttpResponseMessage response = new(code) { Content = new ByteArrayContent([]) };
        response.Content.Headers.ContentLength = length;
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return response;
    }

    private StoragePresignTicket NewTicket(string method) => new()
    {
        Method = method,
        OrganizationId = s_organization,
        ObjectId = s_object,
        ObjectKey = "organization/key",
        ContentType = "application/octet-stream",
        SizeBytes = 0,
        ExpiresAtUnixMs = this._time.GetUtcNow().AddMinutes(1).ToUnixTimeMilliseconds(),
    };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Dictionary<Uri, string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null && request.Method == HttpMethod.Post)
            {
                this.Bodies[request.RequestUri!] = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            return respond(request);
        }
    }
}
