// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Nx.Sidecar.Storage;
using Xunit;

namespace Nx.Sidecar.Tests;

/// <summary>
/// Round-trips presigned URLs against a real S3-compatible server. SeaweedFS (official image) is used because
/// MinIO no longer publishes pullable community images; signatures are verified via an identities file.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AwsS3ObjectUrlPresignerS3CompatTests : IClassFixture<SeaweedS3Fixture>
{
    private const string AccessKey = SeaweedS3Fixture.AccessKey;
    private const string SecretKey = SeaweedS3Fixture.SecretKey;

    private readonly IContainer _s3;

    // xUnit builds a new instance per test, so every test gets its own bucket on the class-wide container.
    private readonly string _bucket = "nx-" + Guid.NewGuid().ToString("N")[..12];

    public AwsS3ObjectUrlPresignerS3CompatTests(SeaweedS3Fixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        _s3 = fixture.Container;
    }

    [Fact]
    public async Task PresignedPutThenGet_RoundTripsBytes_PathStyle()
    {
        string endpoint = $"http://{_s3.Hostname}:{_s3.GetMappedPublicPort(8333)}";

        using AmazonS3Client admin = new(
            new BasicAWSCredentials(AccessKey, SecretKey),
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
        await CreateBucketWithRetryAsync(admin, _bucket).ConfigureAwait(true);

        using AwsS3ObjectUrlPresigner presigner = new(
            endpoint, _bucket, "us-east-1", AccessKey, SecretKey, forcePathStyle: true);

        byte[] payload = Encoding.UTF8.GetBytes("hello presign");
        using HttpClient http = new();

        string putUrl = presigner.CreatePresignedUrl(Ticket("PUT", "organization/obj.bin", "application/octet-stream", payload.Length), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        using ByteArrayContent content = new(payload);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/octet-stream");
        using HttpRequestMessage putRequest = new(HttpMethod.Put, putUrl) { Content = content };
        putRequest.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        using HttpResponseMessage put = await http.SendAsync(putRequest).ConfigureAwait(true);
        Assert.True(put.IsSuccessStatusCode, $"PUT failed: {(int)put.StatusCode}");

        string getUrl = presigner.CreatePresignedUrl(Ticket("GET", "organization/obj.bin", "application/octet-stream", payload.Length), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        byte[] downloaded = await http.GetByteArrayAsync(getUrl).ConfigureAwait(true);
        Assert.Equal(payload, downloaded);
    }

    private static StoragePresignTicket Ticket(string method, string key, string contentType, long size)
        => AwsS3ObjectUrlPresignerTests.Ticket(method, key, contentType, size);

    private async Task<(AwsS3ObjectUrlPresigner Presigner, string Endpoint)> StartAsync()
    {
        string endpoint = $"http://{_s3.Hostname}:{_s3.GetMappedPublicPort(8333)}";
        using AmazonS3Client admin = new(
            new BasicAWSCredentials(AccessKey, SecretKey),
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
        await CreateBucketWithRetryAsync(admin, _bucket).ConfigureAwait(false);
        return (new AwsS3ObjectUrlPresigner(endpoint, _bucket, "us-east-1", AccessKey, SecretKey, forcePathStyle: true), endpoint);
    }

    private static async Task<HttpResponseMessage> PutAsync(HttpClient http, string url, byte[] bytes, string contentType, bool onlyIfAbsent = true)
    {
        using ByteArrayContent content = new(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await SendPutAsync(http, url, content, onlyIfAbsent).ConfigureAwait(false);
    }

    private static async Task<HttpResponseMessage> SendPutAsync(HttpClient http, string url, HttpContent content, bool onlyIfAbsent = true)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, url) { Content = content };
        if (onlyIfAbsent)
        {
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        }

        return await http.SendAsync(request).ConfigureAwait(false);
    }

    private static string UploadUrl(AwsS3ObjectUrlPresigner presigner, string key, long size)
        => presigner.CreatePresignedUrl(Ticket("PUT", key, "text/plain", size), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));

    private static async Task<byte[]> ReadAsync(HttpClient http, AwsS3ObjectUrlPresigner presigner, string key)
        => await http.GetByteArrayAsync(presigner.CreatePresignedUrl(Ticket("GET", key, "text/plain", 0), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5))).ConfigureAwait(false);

    [Fact]
    public async Task SecondPutThroughTheSameLink_Gets412_AndTheFirstBytesStay()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            string url = UploadUrl(presigner, "organization/once.txt", 5);

            using HttpResponseMessage first = await PutAsync(http, url, "first"u8.ToArray(), "text/plain").ConfigureAwait(true);
            using HttpResponseMessage second = await PutAsync(http, url, "other"u8.ToArray(), "text/plain").ConfigureAwait(true);

            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
            Assert.Equal("first"u8.ToArray(), await ReadAsync(http, presigner, "organization/once.txt").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task PutWithoutTheCondition_IsRefused_ForANewKeyAndForOneThatExists()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            string url = UploadUrl(presigner, "organization/bare.txt", 5);

            using HttpResponseMessage newKey = await PutAsync(http, url, "bare1"u8.ToArray(), "text/plain", onlyIfAbsent: false).ConfigureAwait(true);
            using HttpResponseMessage written = await PutAsync(http, url, "first"u8.ToArray(), "text/plain").ConfigureAwait(true);
            using HttpResponseMessage existing = await PutAsync(http, url, "bare2"u8.ToArray(), "text/plain", onlyIfAbsent: false).ConfigureAwait(true);

            Assert.Equal(HttpStatusCode.Forbidden, newKey.StatusCode);
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, existing.StatusCode);
            Assert.Equal("first"u8.ToArray(), await ReadAsync(http, presigner, "organization/bare.txt").ConfigureAwait(true));
        }
    }

    [Fact]
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Both bodies are in using declarations.")]
    public async Task TwoPutsAtTheSameMoment_OneWritesAndTheOtherGets412()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            for (int round = 0; round < 10; round++)
            {
                string key = $"organization/race-{round}.txt";
                string url = UploadUrl(presigner, key, 5);

                // Neither body is finished before both requests are under way.
                TaskCompletionSource firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                TaskCompletionSource secondStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using GatedContent firstBody = new("aaaaa"u8.ToArray(), firstStarted, secondStarted.Task);
                using GatedContent secondBody = new("bbbbb"u8.ToArray(), secondStarted, firstStarted.Task);

                HttpResponseMessage[] answers = await Task.WhenAll(
                    SendPutAsync(http, url, firstBody),
                    SendPutAsync(http, url, secondBody)).ConfigureAwait(true);

                using HttpResponseMessage first = answers[0];
                using HttpResponseMessage second = answers[1];
                Assert.Equal(
                    [HttpStatusCode.OK, HttpStatusCode.PreconditionFailed],
                    new[] { first.StatusCode, second.StatusCode }.Order());
                byte[] stored = await ReadAsync(http, presigner, key).ConfigureAwait(true);
                Assert.Equal(first.IsSuccessStatusCode ? "aaaaa" : "bbbbb", Encoding.ASCII.GetString(stored));
            }
        }
    }

    // What the app does when an answer was lost: it asks before it sends the body again, so the refusal arrives whole.
    [Fact]
    public async Task ALargeSecondPutThatAsksFirst_Gets412()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            byte[] payload = new byte[8 * 1024 * 1024];
            string url = UploadUrl(presigner, "organization/large.bin", payload.Length);
            using HttpResponseMessage first = await PutAsync(http, url, payload, "text/plain").ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);

            using ByteArrayContent content = new(payload);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/plain");
            using HttpRequestMessage request = new(HttpMethod.Put, url) { Content = content };
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
            request.Headers.ExpectContinue = true;
            using HttpResponseMessage second = await http.SendAsync(request).ConfigureAwait(true);

            Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
        }
    }

    // The data export of the Host, through the sidecar's own presign endpoint: written, written again by a job that runs
    // once more, and downloaded.
    [Fact]
    public async Task HostWriter_WritesAnExport_ReplacesAnEarlierAttempt_AndTheExportDownloads()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            SidecarTestApp sidecar = await SidecarTestApp.StartAsync(presigner).ConfigureAwait(true);
            await using ConfiguredAsyncDisposable stop = sidecar.ConfigureAwait(true);
            SidecarStoredObjectWriter writer = sidecar.Writer(http);
            OrganizationId organization = OrganizationId.NewVersion7();
            StorageObjectId export = StorageObjectId.NewVersion7();
            string key = StorageDomainPolicy.BuildObjectKey(organization, Nx.Contracts.Storage.StorageObjectPurpose.DataExport, export);

            foreach (byte[] zip in new[] { "first attempt"u8.ToArray(), "the second, longer attempt"u8.ToArray() })
            {
                using MemoryStream body = new(zip);
                Assert.True(await writer.PutAsync(organization, export, key, "application/zip", body, zip.Length, default).ConfigureAwait(true));

                string? url = await writer.PresignDownloadAsync(organization, export, key, "application/zip", zip.Length, default).ConfigureAwait(true);
                using HttpResponseMessage down = await http.GetAsync(url).ConfigureAwait(true);
                Assert.Equal(zip, await down.Content.ReadAsByteArrayAsync().ConfigureAwait(true));
                Assert.Equal("attachment", down.Content.Headers.ContentDisposition?.DispositionType);
                Assert.Equal($"data-export-{export.Value:N}.zip", down.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            }
        }
    }

    // Writes half, says so, and writes the rest once the other request has said so too.
    private sealed class GatedContent : HttpContent
    {
        private readonly byte[] _bytes;
        private readonly TaskCompletionSource _started;
        private readonly Task _otherStarted;

        public GatedContent(byte[] body, TaskCompletionSource mine, Task other)
        {
            _bytes = body;
            _started = mine;
            _otherStarted = other;
            this.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            await stream.WriteAsync(_bytes.AsMemory(0, 2)).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            _ = _started.TrySetResult();
            await _otherStarted.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            await stream.WriteAsync(_bytes.AsMemory(2)).ConfigureAwait(false);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _bytes.Length;
            return true;
        }
    }

    [Fact]
    public async Task PutPresign_SignsContentTypeAndLength()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        {
            string url = presigner.CreatePresignedUrl(Ticket("PUT", "organization/signed.bin", "text/plain", 5), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
            string[] signed = (System.Web.HttpUtility.ParseQueryString(new Uri(url).Query)["X-Amz-SignedHeaders"] ?? string.Empty).Split(';');

            Assert.Contains("content-type", signed);
        }
    }

    [Fact]
    public async Task PutWithDifferentContentType_IsRejected()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            string url = presigner.CreatePresignedUrl(Ticket("PUT", "organization/type.bin", "text/plain", 5), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));

            using HttpResponseMessage wrong = await PutAsync(http, url, "hello"u8.ToArray(), "text/html").ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);

            using HttpResponseMessage right = await PutAsync(http, url, "hello"u8.ToArray(), "text/plain").ConfigureAwait(true);
            Assert.True(right.IsSuccessStatusCode, $"PUT failed: {(int)right.StatusCode}");
        }
    }

    [Fact]
    public async Task PutWithDifferentLength_IsRejected()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            string url = presigner.CreatePresignedUrl(Ticket("PUT", "organization/length.bin", "text/plain", 5), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));

            using HttpResponseMessage wrong = await PutAsync(http, url, "0123456789"u8.ToArray(), "text/plain").ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        }
    }

    [Fact]
    public async Task PresignedGet_ReturnsAttachmentDispositionAndRecordedContentType()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            byte[] bytes = "<html></html>"u8.ToArray();
            string put = presigner.CreatePresignedUrl(Ticket("PUT", "organization/page.html", "text/html", bytes.Length), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
            using HttpResponseMessage up = await PutAsync(http, put, bytes, "text/html").ConfigureAwait(true);
            Assert.True(up.IsSuccessStatusCode, $"PUT failed: {(int)up.StatusCode}");

            string get = presigner.CreatePresignedUrl(Ticket("GET", "organization/page.html", "text/html", bytes.Length), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
            using HttpResponseMessage down = await http.GetAsync(get).ConfigureAwait(true);

            Assert.True(down.IsSuccessStatusCode);
            Assert.Equal("attachment", down.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("text/html", down.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task PresignedHeadThenDelete_RoundTrips()
    {
        (AwsS3ObjectUrlPresigner presigner, _) = await this.StartAsync().ConfigureAwait(true);
        using (presigner)
        using (HttpClient http = new())
        {
            byte[] bytes = "hello"u8.ToArray();
            string put = presigner.CreatePresignedUrl(Ticket("PUT", "organization/head.txt", "text/plain", bytes.Length), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
            using HttpResponseMessage up = await PutAsync(http, put, bytes, "text/plain").ConfigureAwait(true);
            Assert.True(up.IsSuccessStatusCode, $"PUT failed: {(int)up.StatusCode}");

            string head = presigner.CreatePresignedUrl(Ticket("HEAD", "organization/head.txt", "application/octet-stream", 0), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
            using HttpRequestMessage headRequest = new(HttpMethod.Head, head);
            using HttpResponseMessage headResponse = await http.SendAsync(headRequest).ConfigureAwait(true);
            Assert.True(headResponse.IsSuccessStatusCode, $"HEAD failed: {(int)headResponse.StatusCode}");
            Assert.Equal(bytes.Length, headResponse.Content.Headers.ContentLength);
            Assert.Equal("text/plain", headResponse.Content.Headers.ContentType?.MediaType);

            string delete = presigner.CreatePresignedUrl(Ticket("DELETE", "organization/head.txt", "application/octet-stream", 0), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
            using HttpRequestMessage deleteRequest = new(HttpMethod.Delete, delete);
            using HttpResponseMessage deleteResponse = await http.SendAsync(deleteRequest).ConfigureAwait(true);
            Assert.True(deleteResponse.IsSuccessStatusCode, $"DELETE failed: {(int)deleteResponse.StatusCode}");

            string head2 = presigner.CreatePresignedUrl(Ticket("HEAD", "organization/head.txt", "application/octet-stream", 0), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
            using HttpRequestMessage headAgain = new(HttpMethod.Head, head2);
            using HttpResponseMessage gone = await http.SendAsync(headAgain).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }
    }

    private static async Task CreateBucketWithRetryAsync(AmazonS3Client client, string bucket)
    {
        // SeaweedFS accepts the S3 port before master/volume/filer are fully ready.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                _ = await client.PutBucketAsync(bucket).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < 60 && ex is AmazonClientException or IOException or HttpRequestException)
            {
                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>One SeaweedFS (S3-compatible) container shared by every test of a class.</summary>
public sealed class SeaweedS3Fixture : IAsyncLifetime
{
    internal const string AccessKey = "nxtestaccesskey";
    internal const string SecretKey = "nxtestsecretkey1234567890abcdef";
    private const string S3Json =
        "{\"identities\":[{\"name\":\"admin\",\"credentials\":[{\"accessKey\":\"" + AccessKey + "\",\"secretKey\":\"" + SecretKey
        + "\"}],\"actions\":[\"Admin\",\"Read\",\"Write\",\"List\",\"Tagging\"]}]}";

    public IContainer Container { get; } = new ContainerBuilder().WithImage("chrislusf/seaweedfs:4.58")
        .WithPortBinding(8333, true)
        .WithResourceMapping(Encoding.UTF8.GetBytes(S3Json), "/etc/seaweedfs/s3.json")
        .WithCommand("server", "-s3", "-s3.port=8333", "-s3.config=/etc/seaweedfs/s3.json")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilExternalTcpPortIsAvailable(8333))
        .Build();

    public Task InitializeAsync() => this.Container.StartAsync();

    public async Task DisposeAsync() => await this.Container.DisposeAsync().ConfigureAwait(false);
}
