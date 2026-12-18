// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading.Tasks;
using Nx.UI.Core.Storage;
using Xunit;

namespace Nx.UI.Tests;

public sealed class MediaDiskCacheTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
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
}
