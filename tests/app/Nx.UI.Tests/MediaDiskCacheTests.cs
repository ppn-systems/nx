// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Storage;
using Xunit;

namespace Nx.UI.Tests;

public sealed class MediaDiskCacheTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
    private static readonly string[] s_expectedSurface = [".ctor", "Contains", "GetPath", "TryReadAsync", "WriteAsync"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-media-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task WriteAsync_ThenContainsAndTryReadAsync_ReturnBytes()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();
        byte[] data = [1, 2, 3, 4];

        Assert.False(cache.Contains(id));
        await cache.WriteAsync(id, data);

        Assert.True(cache.Contains(id));
        Assert.Equal(data, await cache.TryReadAsync(id));
    }

    [Fact]
    public void GetPath_IsMediaScopeObjectIdN()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();

        Assert.Equal(Path.Combine(_root, Scope, id.ToString("N")), cache.GetPath(id));
        _ = Assert.Throws<ArgumentException>(() => cache.GetPath(Guid.Empty));
    }

    [Theory]
    [InlineData("")]
    [InlineData("second-scope")]
    [InlineData("0123456789ABCDEF")]
    [InlineData("0123456789abcde")]
    [InlineData("../123456789abcde")]
    public void Constructor_RejectsNonHexScopeKey(string scopeKey)
        => _ = Assert.Throws<ArgumentException>(() => new MediaDiskCache(scopeKey, _root));

    [Fact]
    public async Task WriteAsync_LeavesNoTempFiles()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();

        await cache.WriteAsync(id, [9, 9, 9]);
        await cache.WriteAsync(id, [8, 8]);

        Assert.Empty(Directory.GetFiles(Path.Combine(_root, Scope), "*.tmp"));
        Assert.Equal(new byte[] { 8, 8 }, await cache.TryReadAsync(id));
    }

    [Fact]
    public async Task Contains_FalseForEmptyGuidAndZeroLengthFile()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();

        Assert.False(cache.Contains(Guid.Empty));
        await cache.WriteAsync(id, []);

        Assert.False(cache.Contains(id));
        Assert.Null(await cache.TryReadAsync(id));
    }

    [Fact]
    public async Task UnixFileModes_AreOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, [1]);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(cache.GetPath(id)));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.Combine(_root, Scope)));
    }

    [Fact]
    public void PublicSurface_IsPinned()
    {
        string[] names =
        [
            .. typeof(MediaDiskCache)
                .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(static m => m.Name)
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(s_expectedSurface, names);
        Assert.DoesNotContain(names, static n => n.StartsWith("Delete", StringComparison.Ordinal) || n.StartsWith("Clear", StringComparison.Ordinal) || n.StartsWith("Wipe", StringComparison.Ordinal) || n.StartsWith("Purge", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WriteAsync_Overwrite_ReturnsNewestBytes()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();

        await cache.WriteAsync(id, [1, 1, 1]);
        await cache.WriteAsync(id, [2, 2, 2, 2]);

        Assert.Equal(new byte[] { 2, 2, 2, 2 }, await cache.TryReadAsync(id));
    }

    [Fact]
    public async Task TryReadAsync_UnknownId_ReturnsNull()
    {
        MediaDiskCache cache = new(Scope, _root);

        Assert.Null(await cache.TryReadAsync(Guid.CreateVersion7()));
    }

    [Fact]
    public async Task TwoScopes_AreIsolated()
    {
        MediaDiskCache a = new("0123456789abcdef", _root);
        MediaDiskCache b = new("fedcba9876543210", _root);
        Guid id = Guid.CreateVersion7();

        await a.WriteAsync(id, [1, 2, 3]);
        Assert.False(b.Contains(id));
        await b.WriteAsync(id, [4, 5, 6]);

        Assert.Equal(new byte[] { 1, 2, 3 }, await a.TryReadAsync(id));
        Assert.Equal(new byte[] { 4, 5, 6 }, await b.TryReadAsync(id));
    }

    [Fact]
    public async Task WriteAsync_CurrentlyStoresPlaintext()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();
        byte[] marker = "Secret-Media-Marker"u8.ToArray();

        await cache.WriteAsync(id, marker);

        Assert.Equal(marker, await File.ReadAllBytesAsync(cache.GetPath(id)));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Response ownership passes to HttpClient.")]
    private sealed class CountingHandler : System.Net.Http.HttpMessageHandler
    {
        public int Gets;

        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken)
        {
            System.Net.Http.HttpResponseMessage response = request.Method == System.Net.Http.HttpMethod.Post
                ? new(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.StringContent("{\"url\":\"https://example.invalid/o\"}", System.Text.Encoding.UTF8, "application/json") }
                : new(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.ByteArrayContent([5, 6, 7]) };
            if (request.Method == System.Net.Http.HttpMethod.Get)
            {
                _ = Interlocked.Increment(ref this.Gets);
            }

            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task SidecarDownload_WritesCacheFile_ThenServesFromDiskWithoutNetwork()
    {
        string scope = Guid.NewGuid().ToString("N")[..16];
        using CountingHandler handler = new();
        using System.Net.Http.HttpClient http = new(handler);
        using Nx.Shell.Services.SidecarStorageHttpClient client = new(scope, http);
        Guid id = Guid.CreateVersion7();
        try
        {
            byte[]? first = await client.DownloadAsync(id, _ => Task.FromResult<(string, string)?>(("https://sidecar.invalid", "t"))).ConfigureAwait(true);
            byte[]? second = await client.DownloadAsync(id, _ => Task.FromResult<(string, string)?>(("https://sidecar.invalid", "t"))).ConfigureAwait(true);

            Assert.Equal(new byte[] { 5, 6, 7 }, first);
            Assert.Equal(first, second);
            Assert.Equal(1, handler.Gets);
            Assert.True(File.Exists(client.Cache.GetPath(id)));
            Assert.EndsWith(Path.Combine(scope, id.ToString("N")), client.Cache.GetPath(id), StringComparison.Ordinal);
        }
        finally
        {
            string dir = Path.GetDirectoryName(client.Cache.GetPath(id))!;
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
