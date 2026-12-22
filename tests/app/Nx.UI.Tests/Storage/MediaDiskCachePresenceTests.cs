// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Storage;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>
/// <see cref="MediaDiskCache.Contains"/> answers from memory. A file changed behind the cache's back shows that: an
/// answer that does not follow the disk was not read from it.
/// </summary>
public sealed class MediaDiskCachePresenceTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-mediapresence-" + Guid.NewGuid().ToString("N"));
    private readonly GatedTimeProvider _time = new();

    public void Dispose()
    {
        this._time.Gate.Set();
        this._time.Gate.Dispose();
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

    private MediaDiskCache NewCache() => new(Scope, _root, maxAge: TimeSpan.FromDays(30), time: _time);

    private async Task<(MediaDiskCache Cache, Guid Id)> WrittenAsync()
    {
        MediaDiskCache cache = this.NewCache();
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);
        await cache.WhenStartupSweepCompletedAsync().ConfigureAwait(true);
        Assert.True(cache.Contains(id));
        return (cache, id);
    }

    [Fact]
    public async Task Contains_RepeatedQuestions_ReadNoMetadata_UntilAReadFails()
    {
        (MediaDiskCache cache, Guid id) = await this.WrittenAsync().ConfigureAwait(true);
        Guid absent = Guid.CreateVersion7();
        Assert.False(cache.Contains(absent));

        File.Copy(cache.GetPath(id), cache.GetPath(absent));
        File.Delete(cache.GetPath(id));

        Assert.True(cache.Contains(id));
        Assert.False(cache.Contains(absent));
        Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(true));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task TryReadAsync_NotThereAnswer_DoesNotReplaceAWriteThatFinishedMeanwhile()
    {
        (MediaDiskCache cache, _) = await this.WrittenAsync().ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        cache.ReadLookedAtDisk = () =>
        {
            cache.ReadLookedAtDisk = null;
            cache.WriteAsync(id, [9]).GetAwaiter().GetResult();
        };

        Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(true));

        Assert.True(cache.Contains(id));
    }

    [Fact]
    public async Task Contains_AfterWrite_IsTrue()
    {
        (MediaDiskCache cache, _) = await this.WrittenAsync().ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        Assert.False(cache.Contains(id));

        await cache.WriteAsync(id, [4]).ConfigureAwait(true);

        Assert.True(cache.Contains(id));
    }

    [Fact]
    public async Task Contains_AfterTheCacheDeletesACorruptFile_IsFalse()
    {
        (MediaDiskCache cache, Guid id) = await this.WrittenAsync().ConfigureAwait(true);
        byte[] bytes = await File.ReadAllBytesAsync(cache.GetPath(id)).ConfigureAwait(true);
        bytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(cache.GetPath(id), bytes).ConfigureAwait(true);

        Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(true));

        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task Contains_AfterSweep_FollowsEvictionAndOutsideRemoval()
    {
        (MediaDiskCache cache, Guid evicted) = await this.WrittenAsync().ConfigureAwait(true);
        Guid removed = Guid.CreateVersion7();
        Guid kept = Guid.CreateVersion7();
        await cache.WriteAsync(removed, [4]).ConfigureAwait(true);
        await cache.WriteAsync(kept, [5]).ConfigureAwait(true);
        File.SetLastWriteTimeUtc(cache.GetPath(evicted), _time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(31));
        File.Delete(cache.GetPath(removed));

        await cache.SweepAsync().ConfigureAwait(true);

        Assert.False(cache.Contains(evicted));
        Assert.False(cache.Contains(removed));
        Assert.True(cache.Contains(kept));
    }

    [Fact]
    public async Task Contains_AfterSweepOfARemovedDirectory_IsFalse()
    {
        (MediaDiskCache cache, Guid id) = await this.WrittenAsync().ConfigureAwait(true);
        Directory.Delete(Path.Combine(_root, Scope), recursive: true);

        await cache.SweepAsync().ConfigureAwait(true);

        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task SweepAsync_ReturnsBeforeTheSweepHasRun()
    {
        (MediaDiskCache cache, _) = await this.WrittenAsync().ConfigureAwait(true);
        _time.Gate.Reset();

        // The sweep reads the clock first. Run on the caller, it would sit at the closed gate and return finished.
        Task sweep = cache.SweepAsync();
        bool finishedOnReturn = sweep.IsCompleted;
        _time.Gate.Set();
        await sweep.ConfigureAwait(true);

        Assert.False(finishedOnReturn);
    }

    private sealed class GatedTimeProvider : TimeProvider
    {
        public ManualResetEventSlim Gate { get; } = new(initialState: true);

        public override DateTimeOffset GetUtcNow()
        {
            _ = this.Gate.Wait(TimeSpan.FromSeconds(10));
            return DateTimeOffset.UtcNow;
        }
    }
}
