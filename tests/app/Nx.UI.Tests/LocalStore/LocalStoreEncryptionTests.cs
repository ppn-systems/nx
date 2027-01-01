// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Nalix.Database.Abstractions.Exceptions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

public sealed class LocalStoreEncryptionTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";
    private const string Title = "Secret-Room-Title";

    private readonly TempFolder _temp = new("nx-enc-");

    private string DbPath => _temp.File("store-1");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task KeyedDb_NoFileHoldsATitleAsText()
    {
        await this.WriteRoomAsync(NewKey()).ConfigureAwait(true);
        Assert.False(await this.AnyFileHoldsAsync(Title).ConfigureAwait(true));
    }

    [Fact]
    public async Task KeyedDb_ReopenWithSameKey_ReturnsData()
    {
        byte[] key = NewKey();
        await this.WriteRoomAsync(key).ConfigureAwait(true);
        Assert.Equal([Title], await this.ReadTitlesAsync(key).ConfigureAwait(true));
    }

    [Fact]
    public async Task KeyedDb_ReopenWithoutKey_CannotReadRooms_AndMovesNothing()
    {
        await this.WriteRoomAsync(NewKey()).ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<DatabaseException>(() => this.ReadTitlesAsync(null)).ConfigureAwait(true);

        Assert.Empty(this.SetAside());
    }

    [Fact]
    public async Task WrongKey_MovesStoreAsideAndStartsEmpty()
    {
        await this.WriteRoomAsync(NewKey()).ConfigureAwait(true);

        Assert.Empty(await this.ReadTitlesAsync(NewKey()).ConfigureAwait(true));
        Assert.Equal([this.DbPath + ".unreadable"], this.SetAside());
        Assert.True(Directory.Exists(this.DbPath));
    }

    [Fact]
    public async Task FileScopeKeyStore_ReturnsSameKeyAcrossInstances_AndFileIsOwnerOnly()
    {
        string root = _temp.File("scopes");
        byte[] first = await Unlocked(new FileScopeKeyStore(root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        byte[] second = await Unlocked(new FileScopeKeyStore(root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(root, ScopeKey, "db.key")));
        }
    }

    [Fact]
    public async Task FileScopeKeyStore_ProtectHooksAreApplied()
    {
        string root = _temp.File("scopes");
        static byte[] Xor(byte[] data) => [.. data.Select(static b => (byte)(b ^ 0xFF))];
        FileScopeKeyStore store = Unlocked(new FileScopeKeyStore(root, Xor, Xor));

        byte[] key = await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        byte[] raw = await File.ReadAllBytesAsync(Path.Combine(root, ScopeKey, "db.key")).ConfigureAwait(true);

        // What the OS wraps is the sealed form, not the key.
        Assert.Equal("NXK2"u8.ToArray(), Xor(raw)[..4]);
        Assert.Equal(-1, Xor(raw).AsSpan().IndexOf(key));
        Assert.Equal(key, await Unlocked(new FileScopeKeyStore(root, Xor, Xor)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true));
    }

    [Fact]
    public async Task KeyStoreUnavailable_DoesNotMoveDatabaseAside()
    {
        string root = _temp.File("scopes");
        string keyFile = Path.Combine(root, ScopeKey, "db.key");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);
        await File.WriteAllBytesAsync(keyFile, [1, 2, 3, 4, 5]).ConfigureAwait(true);
        byte[] dbBytes = [9, 8, 7, 6];
        _ = Directory.CreateDirectory(this.DbPath);
        string stored = Path.Combine(this.DbPath, "db.vault");
        await File.WriteAllBytesAsync(stored, dbBytes).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await Unlocked(new FileScopeKeyStore(root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(dbBytes, await File.ReadAllBytesAsync(stored).ConfigureAwait(true));
        Assert.Empty(this.SetAside());
        Assert.Equal([1, 2, 3, 4, 5], await File.ReadAllBytesAsync(keyFile).ConfigureAwait(true));
    }

    // A pattern "store-1.*" would match the store itself.
    private string[] SetAside()
        => [.. Directory.GetDirectories(_temp.Path).Where(static folder => Path.GetFileName(folder).StartsWith("store-1.", StringComparison.Ordinal))];

    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    private async Task<bool> AnyFileHoldsAsync(string text)
    {
        byte[] needle = Encoding.UTF8.GetBytes(text);
        foreach (string file in Directory.GetFiles(this.DbPath, "*", SearchOption.AllDirectories).Where(static f => Path.GetFileName(f) != "db.lock"))
        {
            byte[] bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(true);
            if (bytes.AsSpan().IndexOf(needle) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private async Task WriteRoomAsync(byte[]? key)
    {
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, databaseKey: key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertRoomAsync(new ConversationRoomItem
            {
                RoomId = Guid.NewGuid(),
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = Title,
                LastActivityAtUtc = DateTimeOffset.UtcNow,
            }).ConfigureAwait(true);
        }
    }

    private async Task<string[]> ReadTitlesAsync(byte[]? key)
    {
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, databaseKey: key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            return [.. (await store.LoadRoomsAsync().ConfigureAwait(true)).Select(static r => r.Title)];
        }
    }

    private static FileScopeKeyStore Unlocked(FileScopeKeyStore store)
    {
        _ = store.Unlock(ScopeKey, LocalDataKey.Share);
        return store;
    }
}
