// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>A file that was taken away leaves the disk and does not come back with a download that was under way.</summary>
public sealed class MediaDiskCacheRemovalTests : IDisposable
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
    public async Task Forget_RemovesTheCopy_AndTakesNoneInAgain()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();
        Guid other = Guid.CreateVersion7();
        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);
        await cache.WriteAsync(other, [4, 5, 6]).ConfigureAwait(true);

        cache.Forget(id);
        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);

        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
        Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(true));
        Assert.Equal([4, 5, 6], await cache.TryReadAsync(other).ConfigureAwait(true));
    }

    [Fact]
    public async Task Forget_DuringAWrite_LeavesNoFile()
    {
        Guid id = Guid.CreateVersion7();
        ForgettingKeys keys = new();
        MediaDiskCache cache = new(Scope, _root, keys);
        // Learned after the write was let in and before the file is moved into place.
        keys.OnKey = () => cache.Forget(id);

        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);

        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task Drop_RemovesTheCopy_WhichCanBeTakenInAgain()
    {
        MediaDiskCache cache = new(Scope, _root);
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);

        cache.Drop(id);
        Assert.False(cache.Contains(id));
        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);

        Assert.True(cache.Contains(id));
    }

    private sealed class ForgettingKeys : IScopeKeyStore
    {
        public Action? OnKey { get; set; }

        public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
        {
            this.OnKey?.Invoke();
            byte[] key = new byte[32];
            key[0] = 7;
            return Task.FromResult(key);
        }
    }
}
