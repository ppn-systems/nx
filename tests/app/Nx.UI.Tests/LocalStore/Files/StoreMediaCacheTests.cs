// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Nalix.Database.Abstractions.Exceptions;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>A new store empties the media cache of its account once: no stored row names what is in it.</summary>
public sealed class StoreMediaCacheTests : IDisposable
{
    private readonly StoreFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string Media => Path.Combine(_folder.Root, "media", StoreFolder.Scope);

    private string Other => Path.Combine(_folder.Root, "media", "fedcba9876543210");

    [Fact]
    public async Task ANewStore_EmptiesTheCacheOfItsAccountOnly()
    {
        string picture = Picture(this.Media);
        string another = Picture(this.Other);

        await this.OpenAndCloseAsync(this.Media).ConfigureAwait(true);

        Assert.False(File.Exists(picture));
        Assert.True(File.Exists(another));
    }

    [Fact]
    public async Task AnOrdinaryOpening_KeepsTheCache()
    {
        await this.OpenAndCloseAsync(this.Media).ConfigureAwait(true);
        string picture = Picture(this.Media);

        await this.OpenAndCloseAsync(this.Media).ConfigureAwait(true);

        Assert.True(File.Exists(picture));
    }

    // The store was made and the app died before the cache was emptied: no mark is in it.
    [Fact]
    public async Task AStoreWithoutTheMark_EmptiesTheCacheAtItsNextOpening()
    {
        await this.OpenAndCloseAsync(media: null).ConfigureAwait(true);
        string picture = Picture(this.Media);

        await this.OpenAndCloseAsync(this.Media).ConfigureAwait(true);

        Assert.False(File.Exists(picture));
    }

    [Fact]
    public async Task AFailedOpening_KeepsTheCache()
    {
        await this.OpenAndCloseAsync(media: null).ConfigureAwait(true);
        // A newer format, as a newer engine writes it: in the vault and in its copy.
        foreach (string name in (string[])["db.vault", "db.vault.bak"])
        {
            string file = Path.Combine(_folder.Path_, name);
            byte[] bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(true);
            bytes[4]++;
            await File.WriteAllBytesAsync(file, bytes).ConfigureAwait(true);
        }

        string picture = Picture(this.Media);

        _ = await Assert.ThrowsAsync<DatabaseEncryptionException>(() => this.OpenAndCloseAsync(this.Media)).ConfigureAwait(true);

        Assert.True(File.Exists(picture));
    }

    private static string Picture(string directory)
    {
        _ = Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    private async Task OpenAndCloseAsync(string? media)
    {
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore
            .OpenAsync(StoreFolder.Scope, _folder.Path_, databaseKey: StoreFolder.Key, mediaDirectory: media).ConfigureAwait(false);
        await store.DisposeAsync().ConfigureAwait(false);
    }
}
