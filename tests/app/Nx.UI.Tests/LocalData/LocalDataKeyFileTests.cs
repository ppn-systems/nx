// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Nx.UI.Storage;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>The key file on disk: what opens it, and what is left of its older form.</summary>
public sealed class LocalDataKeyFileTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";
    private const string OtherScopeKey = "fedcba9876543210";

    private readonly TempFolder _temp = new("nx-datakey-");

    private string Folder => Path.Combine(_temp.Path, ScopeKey);

    private string KeyFile => Path.Combine(this.Folder, "db.key");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task AnOlderKeyFile_IsSealedAtTheFirstOpen_AndNoCopyOfItIsLeft()
    {
        byte[] key = await this.WriteOldFormAsync().ConfigureAwait(true);
        await File.WriteAllBytesAsync(this.KeyFile + ".bak", key).ConfigureAwait(true);
        await File.WriteAllBytesAsync(this.KeyFile + ".0123.tmp", key).ConfigureAwait(true);
        FileScopeKeyStore store = new(_temp.Path);

        using (store.Unlock(ScopeKey, LocalDataKey.Share))
        {
            Assert.Equal(key, await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true));
        }

        Assert.All(
            Directory.GetFiles(this.Folder),
            file => Assert.Equal(-1, File.ReadAllBytes(file).AsSpan().IndexOf(key)));
        Assert.Equal(["db.key"], Directory.GetFiles(this.Folder).Select(Path.GetFileName).Where(static n => !n!.EndsWith(".lock", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WithoutTheValue_NeitherFormOpens_AndTheFileStaysAsItIs()
    {
        _ = await this.WriteOldFormAsync().ConfigureAwait(true);
        await this.AssertClosedAsync(new FileScopeKeyStore(_temp.Path), isPermanent: false).ConfigureAwait(true);

        FileScopeKeyStore store = new(_temp.Path);
        using (store.Unlock(ScopeKey, LocalDataKey.Share))
        {
            _ = await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        }

        // The lease is gone, and so is the value.
        await this.AssertClosedAsync(store, isPermanent: false).ConfigureAwait(true);
        await this.AssertClosedAsync(new FileScopeKeyStore(_temp.Path), isPermanent: false).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheValueOfAnotherMemberOrAnotherAccount_DoesNotOpen()
    {
        FileScopeKeyStore first = new(_temp.Path);
        using (first.Unlock(ScopeKey, LocalDataKey.Share))
        {
            _ = await first.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        }

        FileScopeKeyStore other = new(_temp.Path);
        using IDisposable wrong = other.Unlock(ScopeKey, [.. LocalDataKey.Share.Select(static b => (byte)(b + 1))]);
        using IDisposable elsewhere = other.Unlock(OtherScopeKey, LocalDataKey.Share);

        await this.AssertClosedAsync(other, isPermanent: true).ConfigureAwait(true);
    }

    [Fact]
    public async Task AChangedByte_DoesNotOpen()
    {
        FileScopeKeyStore store = new(_temp.Path);
        using IDisposable lease = store.Unlock(ScopeKey, LocalDataKey.Share);
        _ = await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        byte[] bytes = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(this.KeyFile, bytes).ConfigureAwait(true);

        await this.AssertClosedAsync(store, isPermanent: true).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheValue_StaysWhileAnyOfItsHoldersDoes()
    {
        FileScopeKeyStore store = new(_temp.Path);
        IDisposable first = store.Unlock(ScopeKey, LocalDataKey.Share);
        using IDisposable second = store.Unlock(ScopeKey, LocalDataKey.Share);
        byte[] key = await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        first.Dispose();
        first.Dispose();

        Assert.Equal(key, await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheMediaCache_IsReadOnlyWhileTheValueIsHere()
    {
        FileScopeKeyStore store = new(_temp.Path);
        Guid objectId = Guid.CreateVersion7();
        byte[] picture = RandomNumberGenerator.GetBytes(64);
        MediaDiskCache cache = new(ScopeKey, _temp.File("media"), store);

        using (store.Unlock(ScopeKey, LocalDataKey.Share))
        {
            await cache.WriteAsync(objectId, picture).ConfigureAwait(true);
            Assert.Equal(picture, await cache.TryReadAsync(objectId).ConfigureAwait(true));
        }

        Assert.Null(await cache.TryReadAsync(objectId).ConfigureAwait(true));

        using (store.Unlock(ScopeKey, LocalDataKey.Share))
        {
            // Nothing was thrown away while it was closed.
            Assert.Equal(picture, await cache.TryReadAsync(objectId).ConfigureAwait(true));
        }
    }

    // A value the server no longer gives: a server set up anew, or restored from an older backup.
    [Fact]
    public async Task AValueThatOpensNothing_SetsTheFilesAsideOnlyWhenAsked()
    {
        FileScopeKeyStore first = new(_temp.Path);
        using (first.Unlock(ScopeKey, LocalDataKey.Share))
        {
            _ = await first.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        }

        string folder = first.GetStoreDirectory(ScopeKey);

        // The store, one set aside as damaged, and the mark of damage.
        string[] kept = [folder, folder + ".damaged"];
        foreach (string path in kept)
        {
            _ = Directory.CreateDirectory(path);
            await File.WriteAllTextAsync(Path.Combine(path, "db.vault"), "data").ConfigureAwait(true);
        }

        await File.WriteAllTextAsync(folder + ".damage-found", "data").ConfigureAwait(true);

        byte[] sealedFile = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        FileScopeKeyStore store = new(_temp.Path, retryDelay: static (_, _) => Task.CompletedTask);

        // Without a value nothing can be judged, so nothing moves.
        await store.SetAsideUnreadableAsync(ScopeKey).ConfigureAwait(true);
        Assert.Equal(sealedFile, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));

        using IDisposable lease = store.Unlock(ScopeKey, [.. LocalDataKey.Share.Reverse()]);
        await store.SetAsideUnreadableAsync(ScopeKey).ConfigureAwait(true);

        Assert.False(File.Exists(this.KeyFile));
        Assert.Equal(sealedFile, await File.ReadAllBytesAsync(this.KeyFile + ".lost-key").ConfigureAwait(true));
        foreach (string path in kept)
        {
            Assert.False(Directory.Exists(path));
            Assert.Equal("data", await File.ReadAllTextAsync(Path.Combine(path + ".lost-key", "db.vault")).ConfigureAwait(true));
        }

        Assert.False(File.Exists(folder + ".damage-found"));
        Assert.Equal("data", await File.ReadAllTextAsync(folder + ".damage-found.lost-key").ConfigureAwait(true));
    }

    // As an earlier build left it: the 32 bytes of the key, under no wrap in these tests.
    private async Task<byte[]> WriteOldFormAsync()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        _ = Directory.CreateDirectory(this.Folder);
        await File.WriteAllBytesAsync(this.KeyFile, key).ConfigureAwait(true);
        return key;
    }

    private async Task AssertClosedAsync(FileScopeKeyStore store, bool isPermanent)
    {
        byte[] before = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        ScopeKeyUnavailableException ex = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(() => store.GetOrCreateDatabaseKeyAsync(ScopeKey)).ConfigureAwait(true);
        Assert.Equal(isPermanent, ex.IsPermanent);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
    }
}
