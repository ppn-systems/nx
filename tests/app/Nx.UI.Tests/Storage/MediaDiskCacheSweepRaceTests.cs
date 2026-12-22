// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Storage;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>
/// Reads and writes that happen while a sweep holds an older listing. The sweep is held on its own thread at
/// <see cref="MediaDiskCache.SweepListedFiles"/>, so the order is the same on every run.
/// </summary>
public sealed class MediaDiskCacheSweepRaceTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-mediarace-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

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

    /// <summary>A cache whose one-time startup sweep has already finished, so only the test's sweeps run.</summary>
    private async Task<MediaDiskCache> StartedAsync(long maxBytes = MediaDiskCache.DefaultMaxBytes)
    {
        MediaDiskCache cache = new(Scope, _root, new FixedKeyStore(), maxBytes, time: _time);
        _ = cache.Contains(Guid.CreateVersion7());
        await cache.WhenStartupSweepCompletedAsync().ConfigureAwait(true);
        return cache;
    }

    private static async Task CorruptAsync(MediaDiskCache cache, Guid id)
    {
        byte[] bytes = await File.ReadAllBytesAsync(cache.GetPath(id)).ConfigureAwait(true);
        bytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(cache.GetPath(id), bytes).ConfigureAwait(true);
    }

    private static void DuringNextSweep(MediaDiskCache cache, Func<Task> action)
        => cache.SweepListedFiles = () =>
        {
            cache.SweepListedFiles = null;
            action().GetAwaiter().GetResult();
        };

    [Fact]
    public async Task Sweep_DoesNotBringBackAFileThatAFailedReadDeleted()
    {
        MediaDiskCache cache = await this.StartedAsync().ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);
        await CorruptAsync(cache, id).ConfigureAwait(true);
        DuringNextSweep(cache, async () => Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(false)));

        await cache.SweepAsync().ConfigureAwait(true);

        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task Sweep_DoesNotForgetAWriteMadeAfterItsListing()
    {
        MediaDiskCache cache = await this.StartedAsync().ConfigureAwait(true);
        await cache.WriteAsync(Guid.CreateVersion7(), [1]).ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        DuringNextSweep(cache, () => cache.WriteAsync(id, [2]));

        await cache.SweepAsync().ConfigureAwait(true);

        // Removed behind the cache's back: an answer that stays true was not read from the disk.
        File.Delete(cache.GetPath(id));
        Assert.True(cache.Contains(id));
    }

    [Fact]
    public async Task Sweep_EvictionWinsOverAReadRecordedBeforeIt()
    {
        MediaDiskCache cache = await this.StartedAsync(maxBytes: 10_000).ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();

        // Over the cap, but too new to be evicted until the clock moves.
        await cache.WriteAsync(id, RandomNumberGenerator.GetBytes(20_000)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(1));
        DuringNextSweep(cache, async () => Assert.NotNull(await cache.TryReadAsync(id).ConfigureAwait(false)));

        await cache.SweepAsync().ConfigureAwait(true);

        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task Sweep_CountsAWriteMadeAfterItsListing()
    {
        MediaDiskCache cache = await this.StartedAsync(maxBytes: 10_000).ConfigureAwait(true);
        await cache.WriteAsync(Guid.CreateVersion7(), [1]).ConfigureAwait(true);
        DuringNextSweep(cache, () => cache.WriteAsync(Guid.CreateVersion7(), new byte[9_000]));
        await cache.SweepAsync().ConfigureAwait(true);
        int sweeps = 0;
        cache.SweepListedFiles = () => sweeps++;

        // Over the cap only together with the file written during the sweep.
        await cache.WriteAsync(Guid.CreateVersion7(), new byte[2_000]).ConfigureAwait(true);

        Assert.Equal(1, sweeps);
    }

    [Fact]
    public async Task Sweep_DoesNotCountAFileDeletedAfterItsListing()
    {
        MediaDiskCache cache = await this.StartedAsync(maxBytes: 10_000).ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, new byte[9_000]).ConfigureAwait(true);
        await CorruptAsync(cache, id).ConfigureAwait(true);
        DuringNextSweep(cache, async () => Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(false)));
        await cache.SweepAsync().ConfigureAwait(true);
        int sweeps = 0;
        cache.SweepListedFiles = () => sweeps++;

        await cache.WriteAsync(Guid.CreateVersion7(), new byte[2_000]).ConfigureAwait(true);

        Assert.Equal(0, sweeps);
    }

    private sealed class FixedKeyStore : IScopeKeyStore
    {
        public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Repeat((byte)7, 32).ToArray());
    }
}
