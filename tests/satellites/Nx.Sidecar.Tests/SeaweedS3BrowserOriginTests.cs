// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Nx.Sidecar.Storage;
using Xunit;

namespace Nx.Sidecar.Tests;

/// <summary>
/// What a page of the admin portal gets from a self-host store that was started with the portal's origin in
/// <c>-s3.allowedOrigins</c>: the preflight and the answers to the signed requests, for that origin and for another.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SeaweedS3BrowserOriginTests : IClassFixture<SeaweedS3OriginFixture>
{
    private const string AllowOrigin = "Access-Control-Allow-Origin";

    private readonly IContainer _s3;
    private readonly string _bucket = "nx-" + Guid.NewGuid().ToString("N")[..12];

    public SeaweedS3BrowserOriginTests(SeaweedS3OriginFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        _s3 = fixture.Container;
    }

    [Theory]
    [InlineData(SeaweedS3OriginFixture.PortalOrigin, true)]
    [InlineData("https://another.example.test", false)]
    public async Task SignedRequestsFromAPage_AreAnsweredForTheAllowedOriginOnly(string origin, bool allowed)
    {
        string endpoint = $"http://{_s3.Hostname}:{_s3.GetMappedPublicPort(8333)}";
        using AmazonS3Client admin = new(
            new BasicAWSCredentials(SeaweedS3Fixture.AccessKey, SeaweedS3Fixture.SecretKey),
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
        await CreateBucketAsync(admin, _bucket).ConfigureAwait(true);
        using AwsS3ObjectUrlPresigner presigner = new(
            endpoint, _bucket, "us-east-1", SeaweedS3Fixture.AccessKey, SeaweedS3Fixture.SecretKey, forcePathStyle: true);
        using HttpClient http = new();

        byte[] bytes = "logo"u8.ToArray();
        string put = Link(presigner, "PUT", bytes.Length);
        string get = Link(presigner, "GET", bytes.Length);

        using HttpRequestMessage preflight = new(HttpMethod.Options, put);
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "PUT");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,if-none-match");
        using HttpResponseMessage asked = await http.SendAsync(preflight).ConfigureAwait(true);

        using HttpResponseMessage first = await PutAsync(http, put, bytes, origin).ConfigureAwait(true);
        using HttpResponseMessage again = await PutAsync(http, put, bytes, origin).ConfigureAwait(true);
        using HttpRequestMessage read = new(HttpMethod.Get, get);
        read.Headers.Add("Origin", origin);
        using HttpResponseMessage down = await http.SendAsync(read).ConfigureAwait(true);

        if (!allowed)
        {
            // A browser hands a page no answer that does not name its origin.
            Assert.All([asked, first, again, down], answer => Assert.False(answer.Headers.Contains(AllowOrigin)));
            return;
        }

        Assert.True(asked.IsSuccessStatusCode, $"preflight: {(int)asked.StatusCode}");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, again.StatusCode);
        Assert.Equal(HttpStatusCode.OK, down.StatusCode);
        Assert.All(
            [asked, first, again, down],
            answer => Assert.Equal(origin, Assert.Single(answer.Headers.GetValues(AllowOrigin))));
        Assert.Contains("PUT", Allowed(asked, "Access-Control-Allow-Methods"), StringComparison.OrdinalIgnoreCase);
        string headers = Allowed(asked, "Access-Control-Allow-Headers");
        Assert.True(
            headers == "*" || (headers.Contains("content-type", StringComparison.OrdinalIgnoreCase)
                && headers.Contains("if-none-match", StringComparison.OrdinalIgnoreCase)),
            headers);
    }

    private static string Allowed(HttpResponseMessage answer, string name) => string.Join(",", answer.Headers.GetValues(name));

    private static string Link(AwsS3ObjectUrlPresigner presigner, string method, long size)
        => presigner.CreatePresignedUrl(
            AwsS3ObjectUrlPresignerTests.Ticket(method, "organization/logo.png", "image/png", size),
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5));

    private static async Task<HttpResponseMessage> PutAsync(HttpClient http, string url, byte[] bytes, string origin)
    {
        using ByteArrayContent content = new(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using HttpRequestMessage request = new(HttpMethod.Put, url) { Content = content };
        request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        request.Headers.Add("Origin", origin);
        return await http.SendAsync(request).ConfigureAwait(false);
    }

    private static async Task CreateBucketAsync(AmazonS3Client client, string bucket)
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

/// <summary>A SeaweedFS container started the way the self-host compose file starts it for one portal origin.</summary>
public sealed class SeaweedS3OriginFixture : IAsyncLifetime
{
    internal const string PortalOrigin = "https://portal.example.test";

    private const string S3Json =
        "{\"identities\":[{\"name\":\"admin\",\"credentials\":[{\"accessKey\":\"" + SeaweedS3Fixture.AccessKey
        + "\",\"secretKey\":\"" + SeaweedS3Fixture.SecretKey
        + "\"}],\"actions\":[\"Admin\",\"Read\",\"Write\",\"List\",\"Tagging\"]}]}";

    public IContainer Container { get; } = new ContainerBuilder().WithImage("chrislusf/seaweedfs:4.58")
        .WithPortBinding(8333, true)
        .WithResourceMapping(Encoding.UTF8.GetBytes(S3Json), "/etc/seaweedfs/s3.json")
        .WithCommand("server", "-s3", "-s3.port=8333", "-s3.config=/etc/seaweedfs/s3.json", "-s3.allowedOrigins=" + PortalOrigin)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilExternalTcpPortIsAvailable(8333))
        .Build();

    public Task InitializeAsync() => this.Container.StartAsync();

    public async Task DisposeAsync() => await this.Container.DisposeAsync().ConfigureAwait(false);
}
