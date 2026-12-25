// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Storage;
using Xunit;

namespace Nx.UI.Tests.Storage;

public sealed class MediaDiskCacheEvictionTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
    private static readonly string[] s_wipeWords = ["Delete", "Clear", "Wipe", "Purge"];
    private static readonly string[] s_productionFolders = ["app", "ui", "socket"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-mediaevict-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly FixedKeyStore _store = new();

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

    private string Dir => Path.Combine(_root, Scope);

    private long DirBytes() => Directory.Exists(this.Dir) ? new DirectoryInfo(this.Dir).GetFiles().Sum(static f => f.Length) : 0;

    private MediaDiskCache NewCache(long maxBytes = MediaDiskCache.DefaultMaxBytes, TimeSpan? maxAge = null)
        => new(Scope, _root, _store, maxBytes, maxAge, _time);

    [Fact]
    public async Task Sweep_OverCap_EvictsOldestFirstDownToLowWater()
    {
        MediaDiskCache cache = this.NewCache(maxBytes: 10_000_000);
        Guid[] ids = [.. Enumerable.Range(0, 12).Select(static _ => Guid.CreateVersion7())];
        foreach (Guid id in ids)
        {
            await cache.WriteAsync(id, RandomNumberGenerator.GetBytes(100_000));
        }

        DateTime baseTime = _time.GetUtcNow().UtcDateTime - TimeSpan.FromHours(2);
        for (int i = 0; i < ids.Length; i++)
        {
            File.SetLastWriteTimeUtc(cache.GetPath(ids[i]), baseTime + TimeSpan.FromMinutes(i));
        }

        MediaDiskCache small = this.NewCache(maxBytes: 1_000_000);
        await small.SweepAsync();

        Assert.True(this.DirBytes() <= 900_000);
        Assert.False(File.Exists(cache.GetPath(ids[0])));
        Assert.NotNull(await small.TryReadAsync(ids[^1]));
    }

    [Fact]
    public async Task Sweep_RecentWrites_AreNeverEvicted()
    {
        MediaDiskCache cache = this.NewCache(maxBytes: 50_000);
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, RandomNumberGenerator.GetBytes(200_000));
        await cache.SweepAsync();

        Assert.True(File.Exists(cache.GetPath(id)));
    }

    [Fact]
    public async Task Sweep_IdleBeyondMaxAge_Deleted_ReadRefreshesAge()
    {
        MediaDiskCache cache = this.NewCache(maxAge: TimeSpan.FromDays(30));
        Guid stale = Guid.CreateVersion7();
        Guid read = Guid.CreateVersion7();
        await cache.WriteAsync(stale, [1, 2, 3]);
        await cache.WriteAsync(read, [4, 5, 6]);

        // The one-time startup sweep must have finished on the fresh files so it cannot observe the back-dated state.
        await cache.WhenStartupSweepCompletedAsync();

        DateTime old = _time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(31);
        File.SetLastWriteTimeUtc(cache.GetPath(stale), old);
        File.SetLastWriteTimeUtc(cache.GetPath(read), old);

        Assert.NotNull(await cache.TryReadAsync(read));
        await cache.SweepAsync();

        Assert.False(File.Exists(cache.GetPath(stale)));
        Assert.True(File.Exists(cache.GetPath(read)));
    }

    [Fact]
    public async Task StartupSweep_OnFirstContains_EvictsPreExistingIdleFile()
    {
        MediaDiskCache first = this.NewCache(maxAge: TimeSpan.FromDays(30));
        Guid id = Guid.CreateVersion7();
        await first.WriteAsync(id, [1, 2, 3]);
        await first.WhenStartupSweepCompletedAsync();
        File.SetLastWriteTimeUtc(first.GetPath(id), _time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(31));

        MediaDiskCache second = this.NewCache(maxAge: TimeSpan.FromDays(30));
        _ = second.Contains(Guid.CreateVersion7());
        await second.WhenStartupSweepCompletedAsync();

        Assert.False(File.Exists(first.GetPath(id)));
    }

    [Fact]
    public async Task Sweep_DeletesLegacyPlaintextAndStaleTemp_KeepsEncryptedAndFreshTemp()
    {
        MediaDiskCache cache = this.NewCache();
        Guid good = Guid.CreateVersion7();
        Guid legacy = Guid.CreateVersion7();
        await cache.WriteAsync(good, [1, 2, 3]);
        await cache.WhenStartupSweepCompletedAsync();
        await File.WriteAllBytesAsync(cache.GetPath(legacy), RandomNumberGenerator.GetBytes(2048));
        string staleTmp = cache.GetPath(Guid.CreateVersion7()) + ".aaaa.tmp";
        string freshTmp = cache.GetPath(Guid.CreateVersion7()) + ".bbbb.tmp";
        await File.WriteAllBytesAsync(staleTmp, [1]);
        await File.WriteAllBytesAsync(freshTmp, [1]);
        File.SetLastWriteTimeUtc(staleTmp, _time.GetUtcNow().UtcDateTime - TimeSpan.FromMinutes(11));
        File.SetLastWriteTimeUtc(freshTmp, _time.GetUtcNow().UtcDateTime - TimeSpan.FromMinutes(1));

        await cache.SweepAsync();

        Assert.True(File.Exists(cache.GetPath(good)));
        Assert.False(File.Exists(cache.GetPath(legacy)));
        Assert.False(File.Exists(staleTmp));
        Assert.True(File.Exists(freshTmp));
    }

    [Fact]
    public async Task WriteAsync_OverCap_TriggersSweep()
    {
        MediaDiskCache cache = this.NewCache(maxBytes: 250_000);
        Guid last = Guid.Empty;
        _ = cache.Contains(Guid.CreateVersion7());
        await cache.WhenStartupSweepCompletedAsync();
        for (int i = 0; i < 8; i++)
        {
            last = Guid.CreateVersion7();
            await cache.WriteAsync(last, RandomNumberGenerator.GetBytes(100_000));
            _time.Advance(TimeSpan.FromMinutes(5));
        }

        Assert.True(this.DirBytes() <= 250_000 + 100_100);
        Assert.NotNull(await cache.TryReadAsync(last));
        Assert.True(Directory.GetFiles(this.Dir).Length < 8);
    }

    [Fact]
    public async Task Sweep_DoesNotThrowWhenFileIsOpenForRead_Windows()
    {
        MediaDiskCache cache = this.NewCache(maxAge: TimeSpan.FromDays(1));
        Guid id = Guid.CreateVersion7();
        await cache.WriteAsync(id, [1, 2, 3]);

        // A startup sweep still reading the file would make the exclusive open below fail.
        await cache.WhenStartupSweepCompletedAsync();
        File.SetLastWriteTimeUtc(cache.GetPath(id), _time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(5));

        using FileStream held = new(cache.GetPath(id), FileMode.Open, FileAccess.Read, FileShare.None);
        await cache.SweepAsync();
    }

    // Signing out never deletes local data. The one way to empty the cache is the member's own "Clear" button.
    [Fact]
    public async Task Cache_IsWipedOnlyByTheStorageScreen_SignOutKeepsFiles()
    {
        string[] names = [.. typeof(MediaDiskCache).GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(static m => m.Name)];
        string[] wipes = [.. names.Where(static n => s_wipeWords.Any(word => n.Contains(word, StringComparison.Ordinal)))];
        Assert.Equal([nameof(MediaDiskCache.ClearAll)], wipes);
        Assert.Equal(["LocalStorageUsageService.cs"], FilesContaining($"{nameof(MediaDiskCache)}.{nameof(MediaDiskCache.ClearAll)}("));

        MediaDiskCache first = this.NewCache();
        Guid id = Guid.CreateVersion7();
        await first.WriteAsync(id, [7, 8, 9]);

        MediaDiskCache second = this.NewCache();
        await second.SweepAsync();

        Assert.Equal(new byte[] { 7, 8, 9 }, await second.TryReadAsync(id));
    }

    [Fact]
    public async Task LocalStorageUsageService_MeasureAsync_MediaBytesEqualsEncryptedFilesOnDisk()
    {
        MediaDiskCache cache = new(Scope, Path.Combine(_root, "media"), _store);
        await cache.WriteAsync(Guid.CreateVersion7(), RandomNumberGenerator.GetBytes(10_000));
        await cache.WriteAsync(Guid.CreateVersion7(), RandomNumberGenerator.GetBytes(10_000));
        long expected = new DirectoryInfo(Path.Combine(_root, "media")).GetFiles("*", SearchOption.AllDirectories).Sum(static f => f.Length);

        LocalStorageUsageService usage = new(rootDirectory: _root);
        Nx.UI.Core.Models.StorageUsageSnapshot measured = await usage.MeasureAsync();

        Assert.True(expected > 20_000);
        Assert.Equal(expected, measured.MediaBytes);
    }

    private static string[] FilesContaining(string call)
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Nx.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        return [.. s_productionFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root.FullName, folder), "*.cs", SearchOption.AllDirectories))
            .Where(file => File.ReadAllText(file).Contains(call, StringComparison.Ordinal))
            .Select(static file => Path.GetFileName(file))];
    }

    private sealed class FixedKeyStore : IScopeKeyStore
    {
        public Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Repeat((byte)7, 32).ToArray());
    }
}
