// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Xunit;

namespace Nx.Satellites.Media.Tests;

/// <summary>Real S3 round trip against SeaweedFS (the S3-compatible server the sidecar tests use): the connector uploads under the server-built key and reads it back.</summary>
[Trait("Category", "Integration")]
public sealed class S3MediaBlobStoreIntegrationTests : IClassFixture<SeaweedS3Fixture>, IAsyncLifetime
{
    private const string AccessKey = SeaweedS3Fixture.AccessKey;
    private const string SecretKey = SeaweedS3Fixture.SecretKey;

    private readonly IContainer _s3;

    // xUnit builds a new instance per test, so every test gets its own bucket on the class-wide container.
    private readonly string _bucket = "nx-" + Guid.NewGuid().ToString("N")[..12];

    public S3MediaBlobStoreIntegrationTests(SeaweedS3Fixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        _s3 = fixture.Container;
    }

    private string Endpoint => $"http://{_s3.Hostname}:{_s3.GetMappedPublicPort(8333)}";

    public async Task InitializeAsync()
    {
        using AmazonS3Client admin = this.CreateClient();
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                _ = await admin.PutBucketAsync(_bucket).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < 60 && ex is AmazonClientException or System.IO.IOException or System.Net.Http.HttpRequestException)
            {
                // SeaweedFS accepts the S3 port before master/volume/filer are fully ready.
                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Upload_StoresTheObjectUnderTheExpectedKey_AndReadsItBack()
    {
        using S3MediaBlobStore store = new(new S3BlobStoreSettings(_bucket, AccessKey, SecretKey, this.Endpoint, ForcePathStyle: true));
        Guid organization = Guid.NewGuid();
        Guid id = Guid.NewGuid();
        string key = $"{organization:N}/omni-media/{id:N}";

        await store.PutAsync(key, MediaTestBytes.Png, "image/png", default).ConfigureAwait(true);

        using AmazonS3Client verify = this.CreateClient();
        GetObjectMetadataResponse metadata = await verify.GetObjectMetadataAsync(_bucket, key).ConfigureAwait(true);
        Assert.Equal("image/png", metadata.Headers.ContentType);
        Assert.Equal(MediaTestBytes.Png.Length, metadata.ContentLength);
        Assert.Equal(MediaTestBytes.Png, await store.GetAsync(key, 1024, default).ConfigureAwait(true));
        Assert.Matches($"^{organization:N}/omni-media/{id:N}$", key);
    }

    [Fact]
    public async Task Get_RefusesObjectsLargerThanTheCap_AndReportsMissingKeys()
    {
        using S3MediaBlobStore store = new(new S3BlobStoreSettings(_bucket, AccessKey, SecretKey, this.Endpoint, ForcePathStyle: true));
        await store.PutAsync("big/object", new byte[4096], "application/octet-stream", default).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<MediaStorageException>(() => store.GetAsync("big/object", 1024, default)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<MediaStorageException>(() => store.GetAsync("does/not/exist", 1024, default)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Delete_RemovesTheObject_AndAcceptsAnAbsentKey()
    {
        using S3MediaBlobStore store = new(new S3BlobStoreSettings(_bucket, AccessKey, SecretKey, this.Endpoint, ForcePathStyle: true));
        await store.PutAsync("to/remove", MediaTestBytes.Png, "image/png", default).ConfigureAwait(true);

        await store.DeleteAsync("to/remove", default).ConfigureAwait(true);
        await store.DeleteAsync("to/remove", default).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<MediaStorageException>(() => store.GetAsync("to/remove", 1024, default)).ConfigureAwait(true);
    }

    private AmazonS3Client CreateClient()
        => new(
            new BasicAWSCredentials(AccessKey, SecretKey),
            new AmazonS3Config { ServiceURL = this.Endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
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
