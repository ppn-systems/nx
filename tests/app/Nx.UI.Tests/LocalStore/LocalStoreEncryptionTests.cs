// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

public sealed class LocalStoreEncryptionTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";
    private const string Title = "Secret-Room-Title";

    private static readonly byte[] s_plainHeader = "SQLite format 3\0"u8.ToArray();

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-enc-" + Guid.NewGuid().ToString("N"));

    private string DbPath => Path.Combine(this._dir, "workspace.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(this._dir))
            {
                Directory.Delete(this._dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task KeyedDb_FileHeaderIsNotPlainSqlite()
    {
        await this.WriteRoomAsync(NewKey()).ConfigureAwait(true);
        Assert.False(this.HasPlainHeader());
    }

    [Fact]
    public async Task KeyedDb_ReopenWithSameKey_ReturnsData()
    {
        byte[] key = NewKey();
        await this.WriteRoomAsync(key).ConfigureAwait(true);
        Assert.Equal([Title], await this.ReadTitlesAsync(key).ConfigureAwait(true));
    }

    [Fact]
    public async Task KeyedDb_ReopenWithoutKey_CannotReadRooms()
    {
        await this.WriteRoomAsync(NewKey()).ConfigureAwait(true);
        string[] titles;
        try
        {
            titles = await this.ReadTitlesAsync(null).ConfigureAwait(true);
        }
        catch (SqliteException)
        {
            return;
        }

        Assert.DoesNotContain(Title, titles);
        Assert.DoesNotContain(Title, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(this.DbPath).ConfigureAwait(true)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PlaintextDb_IsEncryptedInPlace_DataPreserved()
    {
        await this.WriteRoomAsync(null).ConfigureAwait(true);
        Assert.True(this.HasPlainHeader());

        byte[] key = NewKey();
        Assert.Equal([Title], await this.ReadTitlesAsync(key).ConfigureAwait(true));
        Assert.False(this.HasPlainHeader());
        Assert.Empty(Directory.GetFiles(this._dir, "*.unreadable-*"));
    }

    [Fact]
    public async Task WrongKey_MovesFileAsideAndStartsEmpty()
    {
        await this.WriteRoomAsync(NewKey()).ConfigureAwait(true);

        Assert.Empty(await this.ReadTitlesAsync(NewKey()).ConfigureAwait(true));
        _ = Assert.Single(Directory.GetFiles(this._dir, "workspace.db.unreadable-*"));
        Assert.True(File.Exists(this.DbPath));
    }

    [Fact]
    public async Task FileScopeKeyStore_ReturnsSameKeyAcrossInstances_AndFileIsOwnerOnly()
    {
        string root = Path.Combine(this._dir, "scopes");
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
        string root = Path.Combine(this._dir, "scopes");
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
        string root = Path.Combine(this._dir, "scopes");
        string keyFile = Path.Combine(root, ScopeKey, "db.key");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);
        await File.WriteAllBytesAsync(keyFile, [1, 2, 3, 4, 5]).ConfigureAwait(true);
        byte[] dbBytes = [9, 8, 7, 6];
        _ = Directory.CreateDirectory(this._dir);
        await File.WriteAllBytesAsync(this.DbPath, dbBytes).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await Unlocked(new FileScopeKeyStore(root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(dbBytes, await File.ReadAllBytesAsync(this.DbPath).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(this._dir, "workspace.db.unreadable-*"));
        Assert.Equal([1, 2, 3, 4, 5], await File.ReadAllBytesAsync(keyFile).ConfigureAwait(true));
    }

    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    private bool HasPlainHeader()
    {
        byte[] head = new byte[16];
        using FileStream fs = new(this.DbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        _ = fs.Read(head, 0, head.Length);
        return head.AsSpan().SequenceEqual(s_plainHeader);
    }

    private async Task WriteRoomAsync(byte[]? key)
    {
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, databaseKey: key).ConfigureAwait(true);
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
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, databaseKey: key).ConfigureAwait(true);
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
