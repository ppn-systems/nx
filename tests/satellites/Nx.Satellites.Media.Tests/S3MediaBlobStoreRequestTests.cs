// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Satellites.Media.Tests;

/// <summary>
/// What the store puts on the wire. Cloudflare R2 refuses the SDK's streaming signature, so an upload is one plain body whose
/// hash is signed; no container needed.
/// </summary>
public sealed class S3MediaBlobStoreRequestTests
{
    // Headers that R2's S3 compatibility page lists as not implemented for reading and removing an object, and the checksum
    // request of the SDK, which that page does not list at all.
    private static readonly string[] s_refusedOnReadAndRemove =
    [
        "x-amz-checksum-mode",
        "x-amz-request-payer",
        "x-amz-expected-bucket-owner",
        "x-amz-mfa",
        "x-amz-bypass-governance-retention",
    ];

    [Theory]
    [InlineData(0, true, null)]
    [InlineData(0, false, null)]
    [InlineData(64, true, null)]
    [InlineData(64, false, null)]
    [InlineData(300 * 1024, true, null)]
    [InlineData(300 * 1024, false, null)]
    [InlineData(64, true, "AES256")]
    [InlineData(300 * 1024, false, "AES256")]
    public async Task Put_SendsOnePlainBodyWithItsHashSigned(int size, bool pathStyle, string? sse)
    {
        byte[] bytes = new byte[size];
        new Random(634).NextBytes(bytes);

        CapturedRequest request = await CaptureAsync(
            pathStyle, sse, [], (store, ct) => store.PutAsync("a/b", bytes, "image/png", ct));

        Assert.Equal("PUT", request.Method);
        // A loopback address has no host name to put the bucket in, so the SDK keeps it in the path either way.
        Assert.Equal("/bucket/a/b", request.Target.Split('?')[0]);
        Assert.Equal(size.ToString(System.Globalization.CultureInfo.InvariantCulture), request.Headers["Content-Length"]);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), request.Headers["x-amz-content-sha256"]);
        Assert.False(request.Headers.ContainsKey("Content-Encoding"));
        Assert.False(request.Headers.ContainsKey("Transfer-Encoding"));
        Assert.False(request.Headers.ContainsKey("x-amz-decoded-content-length"));
        Assert.False(request.Headers.ContainsKey("x-amz-trailer"));
        Assert.False(request.Headers.ContainsKey("x-amz-sdk-checksum-algorithm"));
        Assert.DoesNotContain(request.Headers.Keys, name => name.StartsWith("x-amz-checksum-", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("image/png", request.Headers["Content-Type"]);
        Assert.Equal(sse, request.Headers.GetValueOrDefault("x-amz-server-side-encryption"));
        Assert.Equal(bytes, request.Body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Get_AsksForNothingR2DoesNotHave(bool pathStyle)
    {
        byte[] stored = MediaTestBytes.Png;
        byte[] read = [];

        CapturedRequest request = await CaptureAsync(
            pathStyle, "AES256", stored, async (store, ct) => read = await store.GetAsync("a/b", 1024, ct).ConfigureAwait(false));

        Assert.Equal("GET", request.Method);
        Assert.Equal("/bucket/a/b", request.Target.Split('?')[0]);
        AssertNothingRefused(request);
        Assert.Equal(stored, read);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_AsksForNothingR2DoesNotHave(bool pathStyle)
    {
        CapturedRequest request = await CaptureAsync(pathStyle, "AES256", [], (store, ct) => store.DeleteAsync("a/b", ct));

        Assert.Equal("DELETE", request.Method);
        Assert.Equal("/bucket/a/b", request.Target.Split('?')[0]);
        AssertNothingRefused(request);
    }

    private static void AssertNothingRefused(CapturedRequest request)
    {
        Assert.Empty(request.Headers.Keys.Intersect(s_refusedOnReadAndRemove, StringComparer.OrdinalIgnoreCase));
        Assert.False(request.Headers.ContainsKey("x-amz-server-side-encryption"));
        Assert.Empty(request.Body);
    }

    private static async Task<CapturedRequest> CaptureAsync(
        bool pathStyle,
        string? sse,
        byte[] answerBody,
        Func<S3MediaBlobStore, CancellationToken, Task> call)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        using S3CaptureServer server = new();
        using S3MediaBlobStore store = new(new S3BlobStoreSettings(
            "bucket",
            "access",
            "secretsecretsecret",
            $"http://127.0.0.1:{server.Port}",
            ForcePathStyle: pathStyle,
            ServerSideEncryption: sse));

        Task<CapturedRequest> captured = server.CaptureAsync(answerBody, limit.Token);
        await call(store, limit.Token).ConfigureAwait(false);
        return await captured.ConfigureAwait(false);
    }
}
