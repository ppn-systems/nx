// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net.Http;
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
/// Round-trips presigned URLs against a real S3-compatible server. SeaweedFS (official image) is used because
/// MinIO no longer publishes pullable community images; signatures are verified via an identities file.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AwsS3ObjectUrlPresignerS3CompatTests : IAsyncLifetime
{
    private const string AccessKey = "nxtestaccesskey";
    private const string SecretKey = "nxtestsecretkey1234567890abcdef";
    private const string S3Json =
        "{\"identities\":[{\"name\":\"admin\",\"credentials\":[{\"accessKey\":\"" + AccessKey + "\",\"secretKey\":\"" + SecretKey
        + "\"}],\"actions\":[\"Admin\",\"Read\",\"Write\",\"List\",\"Tagging\"]}]}";

    private readonly IContainer _s3 = new ContainerBuilder().WithImage("chrislusf/seaweedfs:4.58")
        .WithPortBinding(8333, true)
        .WithResourceMapping(Encoding.UTF8.GetBytes(S3Json), "/etc/seaweedfs/s3.json")
        .WithCommand("server", "-s3", "-s3.port=8333", "-s3.config=/etc/seaweedfs/s3.json")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilExternalTcpPortIsAvailable(8333))
        .Build();

    public Task InitializeAsync() => _s3.StartAsync();

    public async Task DisposeAsync() => await _s3.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task PresignedPutThenGet_RoundTripsBytes_PathStyle()
    {
        string endpoint = $"http://{_s3.Hostname}:{_s3.GetMappedPublicPort(8333)}";

        using AmazonS3Client admin = new(
            new BasicAWSCredentials(AccessKey, SecretKey),
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
        await CreateBucketWithRetryAsync(admin, "nx-test").ConfigureAwait(true);

        using AwsS3ObjectUrlPresigner presigner = new(
            endpoint, "nx-test", "us-east-1", AccessKey, SecretKey, forcePathStyle: true);

        byte[] payload = Encoding.UTF8.GetBytes("hello presign");
        using HttpClient http = new();

        string putUrl = presigner.CreatePresignedUrl("PUT", "org/obj.bin", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        using ByteArrayContent content = new(payload);
        using HttpResponseMessage put = await http.PutAsync(putUrl, content).ConfigureAwait(true);
        Assert.True(put.IsSuccessStatusCode, $"PUT failed: {(int)put.StatusCode}");

        string getUrl = presigner.CreatePresignedUrl("GET", "org/obj.bin", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        byte[] downloaded = await http.GetByteArrayAsync(getUrl).ConfigureAwait(true);
        Assert.Equal(payload, downloaded);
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
