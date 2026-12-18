// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Nx.Sidecar.Storage;
using Testcontainers.Minio;
using Xunit;

namespace Nx.Sidecar.Tests;

[Trait("Category", "Integration")]
public sealed class AwsS3ObjectUrlPresignerMinioTests : IAsyncLifetime
{
    private readonly MinioContainer _minio = new MinioBuilder().WithImage("quay.io/minio/minio:RELEASE.2024-12-18T13-15-44Z").Build();

    public Task InitializeAsync() => _minio.StartAsync();

    public async Task DisposeAsync() => await _minio.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task PresignedPutThenGet_RoundTripsBytes_PathStyle()
    {
        string endpoint = _minio.GetConnectionString();
        if (!endpoint.Contains("://", StringComparison.Ordinal))
        {
            endpoint = "http://" + endpoint;
        }

        using AmazonS3Client admin = new(
            new BasicAWSCredentials(_minio.GetAccessKey(), _minio.GetSecretKey()),
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
        _ = await admin.PutBucketAsync("nx-test").ConfigureAwait(true);

        using AwsS3ObjectUrlPresigner presigner = new(
            endpoint, "nx-test", "us-east-1", _minio.GetAccessKey(), _minio.GetSecretKey(), forcePathStyle: true);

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
}
