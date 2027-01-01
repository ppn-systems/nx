// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>A full disk at opening, writing and checkpoint: nothing is moved or lost, and it works once there is room.</summary>
public sealed class StoreFullDiskTests : IDisposable
{
    private readonly StoreFolder _folder = new();
    private readonly TestDisk _disk = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task AtOpening_NothingIsSetAside_AndItOpensOnceThereIsRoom()
    {
        _disk.RefuseNow();

        _ = await Assert.ThrowsAnyAsync<IOException>(() => _folder.OpenAsync(StoreFolder.Key, _disk.Settings)).ConfigureAwait(true);

        Assert.Equal(["store-1"], _folder.Entries());
        _disk.FreeNow();
        DiskLocalWorkspaceStore store = await _folder.OpenAsync(StoreFolder.Key, _disk.Settings).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.FillAsync(store, 3).ConfigureAwait(true);
            await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AtAWrite_WhatWasThereStays_AndTheNextWriteWorks()
    {
        DiskLocalWorkspaceStore store = await _folder.OpenAsync(StoreFolder.Key, _disk.Settings).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.FillAsync(store, 3).ConfigureAwait(true);
            await _disk.RefuseAsync(store).ConfigureAwait(true);

            _ = await Assert.ThrowsAnyAsync<IOException>(
                () => store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(4, "m4")])).ConfigureAwait(true);

            Assert.Equal(3, (await store.LoadMessagesAsync(StoreFolder.Room, 400).ConfigureAwait(true)).Count);
            await _disk.FreeAsync(store).ConfigureAwait(true);
            await store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(4, "m4")]).ConfigureAwait(true);
        }

        DiskLocalWorkspaceStore next = await _folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
        await using (next.ConfigureAwait(true))
        {
            Assert.Equal(4, (await next.LoadMessagesAsync(StoreFolder.Room, 400).ConfigureAwait(true)).Count);
            await StoreFolder.AssertDraftAndUnsentAsync(next).ConfigureAwait(true);
        }

        Assert.Equal(["store-1"], _folder.Entries());
    }

    [Fact]
    public async Task AtACheckpoint_ItIsTriedAgainAfterAboutAMinute()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero));
        DiskLocalWorkspaceStore store = await _folder.OpenAsync(StoreFolder.Key, _disk.SettingsAt(time)).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.FillAsync(store, 3).ConfigureAwait(true);
            await store.DeleteMessageAsync(StoreFolder.Room, StoreFolder.Id(1)).ConfigureAwait(true);
            await _disk.RefuseAsync(store).ConfigureAwait(true);

            await store.CheckpointWhenLeftAsync().ConfigureAwait(true);

            Assert.Equal(0, store.CheckpointCount);
            await _disk.FreeAsync(store).ConfigureAwait(true);
            time.Advance(TimeSpan.FromMinutes(1));
            await StoreFolder.UntilAsync(() => store.CheckpointCount == 1).ConfigureAwait(true);
            await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
        }

        Assert.Equal(["store-1"], _folder.Entries());
    }
}
