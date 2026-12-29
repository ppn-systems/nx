// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Nx.Sidecar.Storage;
using Xunit;

namespace Nx.Sidecar.Tests;

/// <summary>An upload link writes its key once, and no link outlives its ticket.</summary>
public sealed class UploadLinkTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private static string Ticket(string method, TimeSpan left, OrganizationId? organization = null, StorageObjectId? objectId = null, DateTimeOffset? now = null)
        => SidecarTestApp.Signer().Sign(new StoragePresignTicket
        {
            Method = method,
            OrganizationId = organization ?? OrganizationId.NewVersion7(),
            ObjectId = objectId ?? StorageObjectId.NewVersion7(),
            ObjectKey = "organization/obj",
            ContentType = "text/plain",
            SizeBytes = 5,
            ExpiresAtUnixMs = ((now ?? DateTimeOffset.UtcNow) + left).ToUnixTimeMilliseconds(),
        });

    private static async Task<(HttpStatusCode Status, JsonElement Body)> PresignAsync(SidecarTestApp app, string ticket)
    {
        using HttpResponseMessage response = await app.Client.PostAsJsonAsync("/storage/presign", new { ticket }).ConfigureAwait(false);
        return response.IsSuccessStatusCode
            ? (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false))
            : (response.StatusCode, default);
    }

    [Fact]
    public async Task PutAnswer_TellsTheHeaderToSend_AndOtherAnswersTellNone()
    {
        SidecarTestApp app = await SidecarTestApp.StartAsync(new RecordingPresigner()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);

        (_, JsonElement put) = await PresignAsync(app, Ticket("PUT", TimeSpan.FromMinutes(5))).ConfigureAwait(true);
        (_, JsonElement get) = await PresignAsync(app, Ticket("GET", TimeSpan.FromMinutes(5))).ConfigureAwait(true);

        JsonProperty header = Assert.Single(put.GetProperty("headers").EnumerateObject());
        Assert.Equal("If-None-Match", header.Name);
        Assert.Equal("*", header.Value.GetString());
        Assert.False(get.TryGetProperty("headers", out _));
    }

    [Theory]
    [InlineData("PUT", 30, 30)]
    [InlineData("GET", 30, 30)]
    [InlineData("PUT", 300, 300)]
    [InlineData("GET", 3600, 300)]
    public async Task ALink_EndsWithItsTicket_AndNeverLaterThanTheLifetime(string method, int ticketSeconds, int linkSeconds)
    {
        RecordingPresigner presigner = new();
        FakeTimeProvider time = new(s_now);
        SidecarTestApp app = await SidecarTestApp.StartAsync(presigner, time).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);

        (HttpStatusCode status, _) = await PresignAsync(app, Ticket(method, TimeSpan.FromSeconds(ticketSeconds), now: s_now)).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((s_now, TimeSpan.FromSeconds(linkSeconds)), Assert.Single(presigner.Links));
    }

    [Theory]
    [InlineData(999, HttpStatusCode.Unauthorized)]
    [InlineData(1000, HttpStatusCode.OK)]
    public async Task ATicketWithLessThanASecondLeft_GetsNoLink(int milliseconds, HttpStatusCode expected)
    {
        FakeTimeProvider time = new(s_now);
        SidecarTestApp app = await SidecarTestApp.StartAsync(new RecordingPresigner(), time).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);

        (HttpStatusCode status, _) = await PresignAsync(app, Ticket("PUT", TimeSpan.FromMilliseconds(milliseconds), now: s_now)).ConfigureAwait(true);

        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task ARealLinkOfATicketWith30SecondsLeft_EndsIn30Seconds()
    {
        using AwsS3ObjectUrlPresigner presigner = new("https://s3.example.test", "nx-bucket", "us-east-1", "AKIATEST", "secret-key", true);
        SidecarTestApp app = await SidecarTestApp.StartAsync(presigner).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);

        (_, JsonElement body) = await PresignAsync(app, Ticket("PUT", TimeSpan.FromSeconds(30))).ConfigureAwait(true);

        Uri url = new(body.GetProperty("url").GetString()!);
        Assert.InRange(int.Parse(System.Web.HttpUtility.ParseQueryString(url.Query)["X-Amz-Expires"]!, System.Globalization.CultureInfo.InvariantCulture), 25, 30);
    }

    [Fact]
    public void OnlyAnUploadUrl_SignsTheCondition()
    {
        using AwsS3ObjectUrlPresigner presigner = new("https://s3.example.test", "nx-bucket", "us-east-1", "AKIATEST", "secret-key", true);

        Assert.Contains("if-none-match", Signed("PUT"));
        foreach (string method in new[] { "GET", "HEAD", "DELETE" })
        {
            Assert.DoesNotContain("if-none-match", Signed(method));
        }

        string[] Signed(string method)
        {
            Uri url = new(presigner.CreatePresignedUrl(AwsS3ObjectUrlPresignerTests.Ticket(method, "k", "text/plain"), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)));
            return System.Web.HttpUtility.ParseQueryString(url.Query)["X-Amz-SignedHeaders"]!.Split(';');
        }
    }

    private static async Task<HttpStatusCode> PutAsync(SidecarTestApp app, string url, HttpContent content, bool onlyIfAbsent = true)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, url) { Content = content };
        if (onlyIfAbsent)
        {
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        }

        using HttpResponseMessage response = await app.Client.SendAsync(request).ConfigureAwait(false);
        return response.StatusCode;
    }

    private static async Task<(string Put, string Get, string File)> DevObjectAsync(SidecarTestApp app)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        (_, JsonElement put) = await PresignAsync(app, Ticket("PUT", TimeSpan.FromMinutes(5), organization, objectId)).ConfigureAwait(false);
        (_, JsonElement get) = await PresignAsync(app, Ticket("GET", TimeSpan.FromMinutes(5), organization, objectId)).ConfigureAwait(false);
        return (
            put.GetProperty("url").GetString()!,
            get.GetProperty("url").GetString()!,
            Path.Combine(app.Directory, organization.Value.ToString("N"), objectId.Value.ToString("N")));
    }

    [Fact]
    public async Task DevelopmentStore_WritesAKeyOnce_AndRefusesAPutWithoutTheCondition()
    {
        SidecarTestApp app = await SidecarTestApp.StartAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);
        (string put, string get, _) = await DevObjectAsync(app).ConfigureAwait(true);
        using ByteArrayContent bare = new("bare!"u8.ToArray());
        using ByteArrayContent first = new("first"u8.ToArray());
        using ByteArrayContent other = new("other"u8.ToArray());

        Assert.Equal(HttpStatusCode.Forbidden, await PutAsync(app, put, bare, onlyIfAbsent: false).ConfigureAwait(true));
        Assert.Equal(HttpStatusCode.OK, await PutAsync(app, put, first).ConfigureAwait(true));
        Assert.Equal(HttpStatusCode.PreconditionFailed, await PutAsync(app, put, other).ConfigureAwait(true));
        Assert.Equal("first"u8.ToArray(), await app.Client.GetByteArrayAsync(get).ConfigureAwait(true));
    }

    [Fact]
    public async Task DevelopmentStore_OfTwoPutsAtTheSameMoment_TakesOne()
    {
        SidecarTestApp app = await SidecarTestApp.StartAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);
        (string put, string get, string file) = await DevObjectAsync(app).ConfigureAwait(true);
        using HeldContent held = new("aaaaa"u8.ToArray());
        using ByteArrayContent quick = new("bbbbb"u8.ToArray());

        // The held request found no object under the key, and writes its part file.
        Task<HttpStatusCode> slow = PutAsync(app, put, held);
        await WaitForPartAsync(file).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, await PutAsync(app, put, quick).ConfigureAwait(true));
        held.Release();

        Assert.Equal(HttpStatusCode.PreconditionFailed, await slow.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
        Assert.Equal("bbbbb"u8.ToArray(), await app.Client.GetByteArrayAsync(get).ConfigureAwait(true));
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    [Fact]
    public async Task DevelopmentStore_ABodyThatBreaksOff_LeavesTheKeyFree()
    {
        SidecarTestApp app = await SidecarTestApp.StartAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);
        (string put, _, string file) = await DevObjectAsync(app).ConfigureAwait(true);
        using HeldContent held = new("aaaaa"u8.ToArray());
        using ByteArrayContent next = new("bbbbb"u8.ToArray());

        Task<HttpStatusCode> broken = PutAsync(app, put, held);
        await WaitForPartAsync(file).ConfigureAwait(true);
        held.Break();
        _ = await Assert.ThrowsAsync<HttpRequestException>(() => broken.WaitAsync(TimeSpan.FromSeconds(30))).ConfigureAwait(true);
        await WaitUntilAsync(() => Directory.GetFiles(Path.GetDirectoryName(file)!).Length == 0).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, await PutAsync(app, put, next).ConfigureAwait(true));
    }

    [Fact]
    public async Task DevelopmentStore_TakesTheHostsExport()
    {
        SidecarTestApp app = await SidecarTestApp.StartAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appStop = app.ConfigureAwait(true);
        using HttpClient http = new();
        SidecarStoredObjectWriter writer = app.Writer(http);
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectId export = StorageObjectId.NewVersion7();
        string key = StorageDomainPolicy.BuildObjectKey(organization, Nx.Contracts.Storage.StorageObjectPurpose.DataExport, export);
        using MemoryStream body = new("export"u8.ToArray());

        Assert.True(await writer.PutAsync(organization, export, key, "application/zip", body, 6, default).ConfigureAwait(true));
        string? url = await writer.PresignDownloadAsync(organization, export, key, "application/zip", 6, default).ConfigureAwait(true);
        using HttpResponseMessage down = await http.GetAsync(url).ConfigureAwait(true);

        Assert.Equal("export"u8.ToArray(), await down.Content.ReadAsByteArrayAsync().ConfigureAwait(true));
        Assert.Equal("attachment", down.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal($"data-export-{export.Value:N}.zip", down.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
    }

    private static Task WaitForPartAsync(string file)
        => WaitUntilAsync(() => Directory.Exists(Path.GetDirectoryName(file)) && Directory.GetFiles(Path.GetDirectoryName(file)!, "*.part").Length == 1);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), limit.Token).ConfigureAwait(false);
        }
    }

    // Sends two bytes, then waits to be told to send the rest or to break off.
    private sealed class HeldContent(byte[] bytes) : HttpContent
    {
        private readonly TaskCompletionSource<bool> _rest = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _ = _rest.TrySetResult(true);

        public void Break() => _ = _rest.TrySetResult(false);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(bytes.AsMemory(0, 2)).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            if (!await _rest.Task.ConfigureAwait(false))
            {
                throw new IOException("Broken off.");
            }

            await stream.WriteAsync(bytes.AsMemory(2)).ConfigureAwait(false);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = bytes.Length;
            return true;
        }
    }

    private sealed class RecordingPresigner : IObjectUrlPresigner
    {
        public List<(DateTimeOffset Now, TimeSpan Lifetime)> Links { get; } = [];

        public string CreatePresignedUrl(StoragePresignTicket ticket, DateTimeOffset nowUtc, TimeSpan lifetime)
        {
            this.Links.Add((nowUtc, lifetime));
            return "https://files.example.test/" + ticket.ObjectKey;
        }
    }
}
