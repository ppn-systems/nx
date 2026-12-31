// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Storage;
using Xunit;

namespace Nx.UI.Tests.Storage;

public sealed class MediaDiskCacheEncryptionTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-mediaenc-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // best effort
        }
    }

    [Fact]
    public async Task WriteAsync_StoresNoPlaintext()
    {
        MediaDiskCache cache = new(Scope, _root, new FakeScopeKeyStore(1));
        Guid id = Guid.CreateVersion7();
        byte[] marker = "Secret-Media-Marker"u8.ToArray();

        await cache.WriteAsync(id, marker);

        byte[] file = await File.ReadAllBytesAsync(cache.GetPath(id));
        Assert.Equal(new byte[] { 0x4E, 0x58, 0x4D, 0x43, 0x01 }, file[..5]);
        Assert.True(file.AsSpan().IndexOf(marker) < 0);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(cache.GetPath(id)));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(65537)]
    [InlineData(131072)]
    [InlineData(1_000_003)]
    public async Task RoundTrip_AcrossSizes(int length)
    {
        FakeScopeKeyStore store = new(1);
        MediaDiskCache writer = new(Scope, _root, store);
        Guid id = Guid.CreateVersion7();
        byte[] data = RandomNumberGenerator.GetBytes(length);

        await writer.WriteAsync(id, data);

        MediaDiskCache reader = new(Scope, _root, store);
        Assert.Equal(data, await reader.TryReadAsync(id));
        long chunks = (length + 65535) / 65536;
        Assert.Equal(25 + length + (16 * chunks), new FileInfo(writer.GetPath(id)).Length);
    }

    [Fact]
    public async Task TryReadAsync_TamperedByte_ReturnsNullAndDeletesFile()
    {
        MediaDiskCache cache = new(Scope, _root, new FakeScopeKeyStore(1));
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, RandomNumberGenerator.GetBytes(5000));
        await cache.WhenStartupSweepCompletedAsync();
        byte[] file = await File.ReadAllBytesAsync(cache.GetPath(id));
        file[100] ^= 0x01;
        await File.WriteAllBytesAsync(cache.GetPath(id), file);
        Assert.True(cache.Contains(id));

        Assert.Null(await cache.TryReadAsync(id));
        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task TryReadAsync_Truncated_ReturnsNullAndDeletesFile()
    {
        MediaDiskCache cache = new(Scope, _root, new FakeScopeKeyStore(1));
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, RandomNumberGenerator.GetBytes(65536 + 1000));
        await cache.WhenStartupSweepCompletedAsync();
        byte[] file = await File.ReadAllBytesAsync(cache.GetPath(id));
        await File.WriteAllBytesAsync(cache.GetPath(id), file[..(25 + 65536 + 16)]);

        Assert.Null(await cache.TryReadAsync(id));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task TryReadAsync_FileCopiedToOtherObjectId_ReturnsNull()
    {
        MediaDiskCache cache = new(Scope, _root, new FakeScopeKeyStore(1));
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        await cache.WriteAsync(a, RandomNumberGenerator.GetBytes(3000));
        await cache.WhenStartupSweepCompletedAsync();
        File.Copy(cache.GetPath(a), cache.GetPath(b));

        Assert.Null(await cache.TryReadAsync(b));
        Assert.False(cache.Contains(b));
        Assert.NotNull(await cache.TryReadAsync(a));
    }

    [Fact]
    public async Task TryReadAsync_DifferentScopeKey_ReturnsNull()
    {
        Guid id = Guid.CreateVersion7();
        MediaDiskCache writer = new(Scope, _root, new FakeScopeKeyStore(1));
        await writer.WriteAsync(id, RandomNumberGenerator.GetBytes(3000));
        MediaDiskCache other = new(Scope, _root, new FakeScopeKeyStore(2));

        Assert.Null(await other.TryReadAsync(id));
        Assert.False(other.Contains(id));
    }

    [Fact]
    public async Task TryReadAsync_LegacyPlaintextFile_ReturnsNullAndDeletesIt()
    {
        MediaDiskCache cache = new(Scope, _root, new FakeScopeKeyStore(1));
        Guid id = Guid.CreateVersion7();
        // The startup sweep runs on the empty cache first, so it is the read that meets the legacy file.
        _ = cache.Contains(Guid.CreateVersion7());
        await cache.WhenStartupSweepCompletedAsync();
        _ = Directory.CreateDirectory(Path.Combine(_root, Scope));
        await File.WriteAllBytesAsync(cache.GetPath(id), RandomNumberGenerator.GetBytes(4096));

        Assert.Null(await cache.TryReadAsync(id));
        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task WriteAsync_EmptyData_WritesNothing()
    {
        MediaDiskCache cache = new(Scope, _root, new FakeScopeKeyStore(1));
        Guid id = Guid.CreateVersion7();

        await cache.WriteAsync(id, []);

        Assert.False(File.Exists(cache.GetPath(id)));
    }

    [Fact]
    public async Task WriteAsync_KeyStoreThrows_DoesNotThrowAndWritesNothing()
    {
        MediaDiskCache cache = new(Scope, _root, new ThrowingKeyStore());
        Guid id = Guid.CreateVersion7();

        await cache.WriteAsync(id, [1, 2, 3]);

        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.Null(await cache.TryReadAsync(id));
    }

    [Fact]
    public async Task DefaultKeyStore_IsEphemeral_RoundTripsInProcessOnly()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();
        byte[] marker = "Secret-Media-Marker-Ephemeral"u8.ToArray();

        await cache.WriteAsync(id, marker);

        Assert.Equal(marker, await cache.TryReadAsync(id));
        byte[] file = await File.ReadAllBytesAsync(cache.GetPath(id));
        Assert.True(file.AsSpan().IndexOf(marker) < 0);
    }

    private sealed class FakeScopeKeyStore(byte seed) : IScopeKeyStore
    {
        public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Repeat(seed, 32).ToArray());
    }

    private sealed class ThrowingKeyStore : IScopeKeyStore
    {
        public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
            => throw new InvalidOperationException("no key");
    }
}
