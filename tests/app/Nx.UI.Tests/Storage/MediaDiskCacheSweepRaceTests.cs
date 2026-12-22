// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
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
    public async Task Read_EvictedBeforeItRecords_WhileTheSweepRuns_IsNotPresent()
    {
        (MediaDiskCache cache, Guid id, FixedKeyStore keys) = await this.IdleFileAsync().ConfigureAwait(true);
        using ManualResetEventSlim listed = new();
        using ManualResetEventSlim release = new();
        Task sweep = Task.CompletedTask;
        cache.SweepListedFiles = () =>
        {
            listed.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(30)));
        };
        cache.ReadLookedAtDisk = () =>
        {
            sweep = cache.SweepAsync();
            Assert.True(listed.Wait(TimeSpan.FromSeconds(30)));
        };

        // Without a key the read returns right after it has recorded what it saw.
        keys.HasKey = false;
        Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(true));
        bool presentWhileSweeping = cache.Contains(id);
        release.Set();
        await sweep.ConfigureAwait(true);

        Assert.False(presentWhileSweeping);
        Assert.False(cache.Contains(id));
    }

    [Fact]
    public async Task Read_EvictedBeforeItRecords_AfterTheSweepEnded_IsNotPresent()
    {
        (MediaDiskCache cache, Guid id, FixedKeyStore keys) = await this.IdleFileAsync().ConfigureAwait(true);
        cache.ReadLookedAtDisk = () => cache.SweepAsync().GetAwaiter().GetResult();
        keys.HasKey = false;

        Assert.Null(await cache.TryReadAsync(id).ConfigureAwait(true));

        Assert.False(File.Exists(cache.GetPath(id)));
        Assert.False(cache.Contains(id));
    }

    /// <summary>A started cache holding one file that the next sweep evicts for its age.</summary>
    private async Task<(MediaDiskCache Cache, Guid Id, FixedKeyStore Keys)> IdleFileAsync()
    {
        FixedKeyStore keys = new();
        MediaDiskCache cache = new(Scope, _root, keys, time: _time);
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, [1, 2, 3]).ConfigureAwait(true);
        await cache.WhenStartupSweepCompletedAsync().ConfigureAwait(true);
        _time.Advance(MediaDiskCache.DefaultMaxAge + TimeSpan.FromDays(1));
        return (cache, id, keys);
    }

    private sealed class FixedKeyStore : IScopeKeyStore
    {
        public bool HasKey { get; set; } = true;

        public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(this.HasKey ? Enumerable.Repeat((byte)7, 32).ToArray() : []);
    }
}
