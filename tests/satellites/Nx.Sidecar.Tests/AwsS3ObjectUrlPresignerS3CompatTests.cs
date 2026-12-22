// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Nx.Domain.Storage;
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
        using HttpResponseMessage put = await http.PutAsync(putUrl, content).ConfigureAwait(true);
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

    private static async Task<HttpResponseMessage> PutAsync(HttpClient http, string url, byte[] bytes, string contentType)
    {
        using ByteArrayContent content = new(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await http.PutAsync(url, content).ConfigureAwait(false);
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
            catch (Exception ex) when (attempt < 60 && ex is AmazonClientException or System.IO.IOException or HttpRequestException)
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
