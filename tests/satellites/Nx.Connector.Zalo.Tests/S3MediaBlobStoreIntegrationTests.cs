// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Nx.Connector.Zalo.Media;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Testcontainers.Minio;
using Xunit;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Real S3 round trip against MinIO: the connector uploads under the server-built key and reads it back.</summary>
[Trait("Category", "Integration")]
public sealed class S3MediaBlobStoreIntegrationTests : IAsyncLifetime
{
    private const string Bucket = "nx-media-test";
    private const string AccessKey = "minioadmin";
    private const string SecretKey = "minioadmin";

    private readonly MinioContainer _minio = new MinioBuilder().WithImage("minio/minio:RELEASE.2025-04-22T22-12-26Z").Build();

    public async Task InitializeAsync()
    {
        await _minio.StartAsync().ConfigureAwait(false);
        using AmazonS3Client admin = this.CreateClient();
        _ = await admin.PutBucketAsync(Bucket).ConfigureAwait(false);
    }

    public async Task DisposeAsync() => await _minio.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Upload_StoresTheObjectUnderTheExpectedKey_AndReadsItBack()
    {
        using S3MediaBlobStore store = new(new ZaloMediaOptions
        {
            Bucket = Bucket,
            Endpoint = _minio.GetConnectionString(),
            AccessKey = AccessKey,
            SecretKey = SecretKey,
            ForcePathStyle = true,
        });
        OrganizationId org = OrganizationId.NewVersion7();
        StorageObjectId id = StorageObjectId.NewVersion7();
        string key = StorageDomainPolicy.BuildObjectKey(org, StorageObjectPurpose.OmniMedia, id);

        await store.PutAsync(key, MediaBytes.Png, "image/png", default).ConfigureAwait(true);

        using AmazonS3Client verify = this.CreateClient();
        GetObjectMetadataResponse metadata = await verify.GetObjectMetadataAsync(Bucket, key).ConfigureAwait(true);
        Assert.Equal("image/png", metadata.Headers.ContentType);
        Assert.Equal(MediaBytes.Png.Length, metadata.ContentLength);
        Assert.Equal(MediaBytes.Png, await store.GetAsync(key, 1024, default).ConfigureAwait(true));
        Assert.Matches($"^{org.Value:N}/omni-media/{id.Value:N}$", key);
    }

    [Fact]
    public async Task Get_RefusesObjectsLargerThanTheCap_AndReportsMissingKeys()
    {
        using S3MediaBlobStore store = new(new ZaloMediaOptions
        {
            Bucket = Bucket,
            Endpoint = _minio.GetConnectionString(),
            AccessKey = AccessKey,
            SecretKey = SecretKey,
            ForcePathStyle = true,
        });
        await store.PutAsync("big/object", new byte[4096], "application/octet-stream", default).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<MediaStorageException>(() => store.GetAsync("big/object", 1024, default)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<MediaStorageException>(() => store.GetAsync("does/not/exist", 1024, default)).ConfigureAwait(true);
    }

    private AmazonS3Client CreateClient()
        => new(
            new BasicAWSCredentials(AccessKey, SecretKey),
            new AmazonS3Config { ServiceURL = _minio.GetConnectionString(), ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
}
