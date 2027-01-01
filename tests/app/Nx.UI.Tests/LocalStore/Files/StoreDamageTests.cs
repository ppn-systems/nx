// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nalix.Database.Abstractions.Exceptions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>A damaged store is set aside and replaced; drafts and unsent messages come across where they can be read.</summary>
public sealed class StoreDamageTests : IDisposable
{
    private const string Aside = "store-1.unreadable";

    private readonly StoreFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // The whole vault is needed to read anything.
    [Fact]
    public async Task ADamagedVault_GivesANewStore_AndKeepsTheOldOneAside()
    {
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        await this.FlipAsync("db.vault", 0.5).ConfigureAwait(true);

        await this.AssertNewStoreAsync(StoreFolder.Key, carried: false).ConfigureAwait(true);

        Assert.Equal(["store-1", Aside], _folder.Entries());
    }

    // A page of messages in the image: opening does not read it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DamageOnlyAReadFinds_IsRepairedAtTheNextOpening_ThoughTheEngineWouldOpen(bool encrypted)
    {
        byte[]? key = encrypted ? StoreFolder.Key : null;
        await this.SeedImageAsync(key).ConfigureAwait(true);
        if (encrypted)
        {
            // An encrypted image is read whole at a start, so its damage is met there.
            await this.FlipAsync("snap", 0.5).ConfigureAwait(true);
            await this.AssertNewStoreAsync(key, carried: false).ConfigureAwait(true);
            Assert.Equal(["store-1", Aside], _folder.Entries());
            return;
        }

        await this.FlipAsync("snap", 0.1).ConfigureAwait(true);
        DiskLocalWorkspaceStore running = await _folder.OpenAsync(key).ConfigureAwait(true);
        await using (running.ConfigureAwait(true))
        {
            _ = await Assert.ThrowsAsync<DatabaseCorruptionException>(() => running.LoadMessagesAsync(StoreFolder.Room, 5000)).ConfigureAwait(true);
        }

        Assert.Equal(["store-1", "store-1.damage-found"], _folder.Entries());
        await this.AssertNewStoreAsync(key, carried: true).ConfigureAwait(true);
        Assert.Equal(["store-1"], _folder.Entries());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADamagedLog_GivesANewStore(bool encrypted)
    {
        byte[]? key = encrypted ? StoreFolder.Key : null;
        await this.SeedImageAsync(key).ConfigureAwait(true);

        // Two commits behind the image, the first of them damaged: not a torn end.
        DiskLocalWorkspaceStore store = await _folder.OpenAsync(key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertMessagesAsync(StoreFolder.Room, [.. Enumerable.Range(3000, 50).Select(static n => StoreFolder.Message(n, "late"))]).ConfigureAwait(true);
            await store.UpsertMessagesAsync(StoreFolder.Room, [.. Enumerable.Range(4000, 50).Select(static n => StoreFolder.Message(n, "later"))]).ConfigureAwait(true);
        }

        await this.FlipAsync("wal", 0.1).ConfigureAwait(true);

        await this.AssertNewStoreAsync(key, carried: true).ConfigureAwait(true);

        // The log may have held more drafts than could be read.
        Assert.Equal(["store-1", Aside], _folder.Entries());
    }

    [Fact]
    public async Task OnlyTheNewestSetAsideStoreIsKept()
    {
        string older = Path.Combine(_folder.Root, Aside);
        _ = Directory.CreateDirectory(older);
        await File.WriteAllTextAsync(Path.Combine(older, "older"), "older").ConfigureAwait(true);
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        await this.FlipAsync("db.vault", 0.5).ConfigureAwait(true);

        await this.AssertNewStoreAsync(StoreFolder.Key, carried: false).ConfigureAwait(true);

        Assert.Equal(["store-1", Aside], _folder.Entries());
        Assert.False(File.Exists(Path.Combine(older, "older")));
    }

    // Killed after the new store was made and before the rescue into it: the set-aside folder is still there.
    [Fact]
    public async Task AReplacementCutShort_IsFinishedByTheNextOpening()
    {
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        Directory.Move(_folder.Path_, _folder.Path_ + ".damaged");
        DiskLocalWorkspaceStore unfinished = await DiskLocalWorkspaceStore
            .OpenAsync(StoreFolder.Scope, Path.Combine(_folder.Root, "other", "store-1"), databaseKey: StoreFolder.Key).ConfigureAwait(true);
        await unfinished.DisposeAsync().ConfigureAwait(true);
        Directory.Move(Path.Combine(_folder.Root, "other", "store-1"), _folder.Path_);
        Directory.Delete(Path.Combine(_folder.Root, "other"));

        await this.AssertNewStoreAsync(StoreFolder.Key, carried: true).ConfigureAwait(true);

        Assert.Equal(["store-1"], _folder.Entries());
    }

    [Fact]
    public async Task WhereTheNewStoreCannotBeWritten_TheSetAsideOneWaitsForTheNextOpening()
    {
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        Directory.Move(_folder.Path_, _folder.Path_ + ".damaged");
        TestDisk disk = new();
        disk.RefuseNow();

        _ = await Assert.ThrowsAnyAsync<IOException>(() => _folder.OpenAsync(StoreFolder.Key, disk.Settings)).ConfigureAwait(true);

        Assert.Contains("store-1.damaged", _folder.Entries());
        await this.AssertNewStoreAsync(StoreFolder.Key, carried: true).ConfigureAwait(true);
        Assert.Equal(["store-1"], _folder.Entries());
    }

    // A file stands where the folder would be renamed to.
    [Fact]
    public async Task AStoreThatCannotBeSetAside_IsLeftAsItIs()
    {
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        await this.FlipAsync("db.vault", 0.5).ConfigureAwait(true);
        await File.WriteAllTextAsync(_folder.Path_ + ".damaged", "in the way").ConfigureAwait(true);
        byte[] vault = await File.ReadAllBytesAsync(Path.Combine(_folder.Path_, "db.vault")).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<InvalidDataException>(() => _folder.OpenAsync(StoreFolder.Key)).ConfigureAwait(true);

        Assert.Equal(vault, await File.ReadAllBytesAsync(Path.Combine(_folder.Path_, "db.vault")).ConfigureAwait(true));
    }

    // Enough to leave the messages in pages of the image, with nothing after it in the log.
    private async Task SeedImageAsync(byte[]? key)
    {
        DiskLocalWorkspaceStore store = await _folder.OpenAsync(key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.FillAsync(store, 2000).ConfigureAwait(true);
            await store.CheckpointWhenLeftAsync().ConfigureAwait(true);
            Assert.Equal(1, store.CheckpointCount);
        }
    }

    private async Task FlipAsync(string prefix, double at)
    {
        string file = Assert.Single(
            Directory.GetFiles(_folder.Path_),
            f => Path.GetFileName(f).StartsWith(prefix, StringComparison.Ordinal) && !f.EndsWith(".idx", StringComparison.Ordinal) && new FileInfo(f).Length > 0);
        byte[] bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(true);
        int offset = (int)(bytes.Length * at);
        for (int i = offset; i < offset + 16; i++)
        {
            bytes[i] ^= 0x5A;
        }

        await File.WriteAllBytesAsync(file, bytes).ConfigureAwait(true);
    }

    private async Task AssertNewStoreAsync(byte[]? key, bool carried)
    {
        DiskLocalWorkspaceStore store = await _folder.OpenAsync(key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            Assert.Empty(await store.LoadMessagesAsync(StoreFolder.Room, 400).ConfigureAwait(true));
            if (carried)
            {
                await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
            }
        }
    }
}
