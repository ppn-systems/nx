// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Protection;
using Xunit;

namespace Nx.UI.Tests.Storage;

public sealed class FileScopeKeyStoreTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-keystore-" + Guid.NewGuid().ToString("N"));

    private string KeyFile => Path.Combine(this._root, ScopeKey, "db.key");

    public void Dispose()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    [Fact]
    public async Task SetAsideUnreadable_MovesAKeyThatNeverReads_AndNothingElse()
    {
        byte[] original = await this.WriteKeyAsync().ConfigureAwait(true);
        int failures = 0;
        FileScopeKeyStore store = new(
            this._root,
            protect: static key => key,
            unprotect: _ =>
            {
                failures++;
                throw new CryptographicException("bad");
            },
            retryDelay: static (_, _) => Task.CompletedTask);

        await store.SetAsideUnreadableAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(3, failures);
        Assert.False(File.Exists(this.KeyFile));
        Assert.Equal(original, await File.ReadAllBytesAsync(this.KeyFile + ".lost-key").ConfigureAwait(true));
    }

    // A killed app leaves a write-ahead log with the newest drafts and unsent messages.
    [Fact]
    public async Task SetAsideUnreadable_TakesTheWriteAheadLogWithItsDatabase()
    {
        _ = await this.WriteKeyAsync().ConfigureAwait(true);
        FileScopeKeyStore store = Unlocked(new FileScopeKeyStore(
            this._root,
            protect: static key => key,
            unprotect: static _ => throw new CryptographicException("bad"),
            retryDelay: static (_, _) => Task.CompletedTask));
        string database = store.GetWorkspaceDatabasePath(ScopeKey);
        foreach (string suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            await File.WriteAllTextAsync(database + suffix, "data" + suffix).ConfigureAwait(true);
        }

        await store.SetAsideUnreadableAsync(ScopeKey).ConfigureAwait(true);

        foreach (string suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            Assert.False(File.Exists(database + suffix));
            Assert.Equal("data" + suffix, await File.ReadAllTextAsync(database + suffix + ".lost-key").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task SetAsideUnreadable_LeavesAKeyThatFailedOnce()
    {
        byte[] original = await this.WriteKeyAsync().ConfigureAwait(true);
        int calls = 0;
        FileScopeKeyStore store = Unlocked(new FileScopeKeyStore(
            this._root,
            protect: static key => key,
            unprotect: stored => calls++ == 0 ? throw new CryptographicException("momentary") : stored,
            retryDelay: static (_, _) => Task.CompletedTask));

        await store.SetAsideUnreadableAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(original, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetAsideUnreadable_LeavesTheKeyOfANewerApp_AndEveryKeyWhileProtectingFails()
    {
        byte[] original = await this.WriteKeyAsync().ConfigureAwait(true);
        FileScopeKeyStore newer = Unlocked(new FileScopeKeyStore(
            this._root,
            protect: static key => key,
            unprotect: static _ => throw new ScopeKeyUnavailableException("newer", null, isPermanent: true)));
        FileScopeKeyStore broken = Unlocked(new FileScopeKeyStore(
            this._root,
            protect: static _ => throw new SecretStoreUnavailableException("locked"),
            unprotect: static _ => throw new CryptographicException("bad")));

        await newer.SetAsideUnreadableAsync(ScopeKey).ConfigureAwait(true);
        await broken.SetAsideUnreadableAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(original, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
    }

    private async Task<byte[]> WriteKeyAsync()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.KeyFile)!);
        await File.WriteAllBytesAsync(this.KeyFile, key).ConfigureAwait(true);
        return key;
    }

    [Fact]
    public async Task Characterize_FirstCallCreates32ByteKey_SecondCallReturnsSame()
    {
        byte[] first = await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        byte[] second = await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Characterize_AbsentFile_IsCreatedAtScopeKeyDbKeyPath()
    {
        Assert.False(File.Exists(this.KeyFile));

        _ = await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.True(File.Exists(this.KeyFile));
    }

    [Fact]
    public async Task UnreadableKeyFile_Transient_ThrowsAndKeepsFileBytes()
    {
        byte[] key = await Unlocked(new FileScopeKeyStore(this._root, Xor, Xor)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);

        Hook hook = new(always: true);
        FileScopeKeyStore failing = Unlocked(new FileScopeKeyStore(this._root, Xor, hook.Unprotect, hook.DelayAsync));
        ScopeKeyUnavailableException ex = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await failing.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(ex.IsPermanent);
        Assert.Equal(3, hook.Calls);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
        Assert.Equal(key, await Unlocked(new FileScopeKeyStore(this._root, Xor, Xor)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true));
    }

    [Fact]
    public async Task UnreadableKeyFile_RetriesThenSucceeds()
    {
        byte[] key = await Unlocked(new FileScopeKeyStore(this._root, Xor, Xor)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Hook hook = new(failFirst: 2);
        byte[] read = await Unlocked(new FileScopeKeyStore(this._root, Xor, hook.Unprotect, hook.DelayAsync)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(key, read);
        // The fourth is the look, after the first use, whether the file is in the current form.
        Assert.Equal(4, hook.Calls);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(100)], hook.Delays);
    }

    [Fact]
    public async Task WrongLengthKeyFile_ThrowsPermanent_AndFileUntouched()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.KeyFile)!);
        byte[] five = [1, 2, 3, 4, 5];
        await File.WriteAllBytesAsync(this.KeyFile, five).ConfigureAwait(true);

        ScopeKeyUnavailableException ex = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.True(ex.IsPermanent);
        Assert.Equal(five, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
    }

    [Fact]
    public async Task UnprotectCryptographicException_ThrowsPermanent_AndFileUntouched()
    {
        _ = await this.WriteKeyAsync().ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        FileScopeKeyStore store = Unlocked(new FileScopeKeyStore(this._root, unprotect: static _ => throw new System.Security.Cryptography.CryptographicException("different user")));

        ScopeKeyUnavailableException ex = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.True(ex.IsPermanent);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
    }

    [Fact]
    public async Task LockedKeyFile_ThrowsAndKeepsFile()
    {
        _ = await this.WriteKeyAsync().ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        Hook hook = new();
        FileScopeKeyStore store = Unlocked(new FileScopeKeyStore(this._root, retryDelay: hook.DelayAsync));

        using (FileStream held = new(this.KeyFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(held.CanRead);
            ScopeKeyUnavailableException ex = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);
            Assert.False(ex.IsPermanent);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
    }

    [Fact]
    public async Task AbsentKey_CreatesOnce_UnderRace()
    {
        FileScopeKeyStore first = Unlocked(new FileScopeKeyStore(this._root));
        FileScopeKeyStore second = Unlocked(new FileScopeKeyStore(this._root));

        byte[][] keys = await Task.WhenAll(
            Task.Run(() => first.GetOrCreateDatabaseKeyAsync(ScopeKey)),
            Task.Run(() => second.GetOrCreateDatabaseKeyAsync(ScopeKey))).ConfigureAwait(true);

        Assert.Equal(32, keys[0].Length);
        Assert.Equal(keys[0], keys[1]);
        Assert.Equal(keys[0], await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
    }

    [Fact]
    public async Task AbsentKey_BothCreatorsSeeAbsent_ThenRace_AgreeOnOneKey() =>
        await this.RunForcedRaceAsync(this._root, ScopeKey).ConfigureAwait(true);

    [Fact]
    public async Task AbsentKey_RaceIsDeterministic_Repeated()
    {
        for (int i = 0; i < 50; i++)
        {
            await this.RunForcedRaceAsync(this._root, Guid.NewGuid().ToString("N")[..16]).ConfigureAwait(true);
        }
    }

    private async Task RunForcedRaceAsync(string root, string scopeKey)
    {
        TaskCompletionSource seenA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource seenB = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource barrier = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FileScopeKeyStore a = Unlocked(new FileScopeKeyStore(root, null, null, null, async _ => { seenA.SetResult(); await barrier.Task.ConfigureAwait(false); }), scopeKey);
        FileScopeKeyStore b = Unlocked(new FileScopeKeyStore(root, null, null, null, async _ => { seenB.SetResult(); await barrier.Task.ConfigureAwait(false); }), scopeKey);

        Task<byte[]> ta = Task.Run(() => a.GetOrCreateDatabaseKeyAsync(scopeKey));
        Task<byte[]> tb = Task.Run(() => b.GetOrCreateDatabaseKeyAsync(scopeKey));
        await Task.WhenAll(seenA.Task, seenB.Task).ConfigureAwait(true);
        barrier.SetResult();
        byte[][] keys = await Task.WhenAll(ta, tb).ConfigureAwait(true);

        string dir = Path.Combine(root, scopeKey);
        string file = Path.Combine(dir, "db.key");
        Assert.Equal(32, keys[0].Length);
        Assert.Equal(keys[0], keys[1]);
        Assert.True(File.Exists(file));
        Assert.Equal(keys[0], await Unlocked(new FileScopeKeyStore(root), scopeKey).GetOrCreateDatabaseKeyAsync(scopeKey).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
    }

    [Fact]
    public async Task AbsentKey_LoserWaitsForLock_ThenReadsWinnersKey()
    {
        TaskCompletionSource aHoldsLock = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource bMayRetry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource bRetrying = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int bDelays = 0;
        FileScopeKeyStore a = Unlocked(new FileScopeKeyStore(this._root, null, null, null, null, async _ => { aHoldsLock.SetResult(); await releaseA.Task.ConfigureAwait(false); }));
        FileScopeKeyStore b = Unlocked(new FileScopeKeyStore(this._root, null, null, async (_, _) => { _ = Interlocked.Increment(ref bDelays); _ = bRetrying.TrySetResult(); await bMayRetry.Task.ConfigureAwait(false); }));

        Task<byte[]> ta = Task.Run(() => a.GetOrCreateDatabaseKeyAsync(ScopeKey));
        await aHoldsLock.Task.ConfigureAwait(true);
        Task<byte[]> tb = Task.Run(() => b.GetOrCreateDatabaseKeyAsync(ScopeKey));
        await bRetrying.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        releaseA.SetResult();
        byte[] keyA = await ta.ConfigureAwait(true);
        bMayRetry.SetResult();
        byte[] keyB = await tb.ConfigureAwait(true);

        Assert.Equal(keyA, keyB);
        Assert.Equal(keyA, await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true));
        Assert.True(bDelays >= 1);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
    }

    [Fact]
    public async Task LockHeldTooLong_ThrowsTransient_AndCreatesNothing()
    {
        string dir = Path.GetDirectoryName(this.KeyFile)!;
        _ = Directory.CreateDirectory(dir);
        Hook hook = new();
        FileScopeKeyStore store = Unlocked(new FileScopeKeyStore(this._root, retryDelay: hook.DelayAsync));

        using (FileStream held = new(Path.Combine(dir, "db.key.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(held.CanWrite);
            ScopeKeyUnavailableException ex = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);
            Assert.False(ex.IsPermanent);
        }

        Assert.False(File.Exists(this.KeyFile));
    }

    [Fact]
    public async Task ExistingKey_IsReadWithoutTakingTheLock()
    {
        byte[] key = await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        using FileStream held = new(Path.Combine(Path.GetDirectoryName(this.KeyFile)!, "db.key.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.True(held.CanWrite);
        byte[] again = await Unlocked(new FileScopeKeyStore(this._root)).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        Assert.Equal(key, again);
    }

    [Fact]
    public async Task FailedWrite_LeavesNoTempFile()
    {
        FileScopeKeyStore store = Unlocked(new FileScopeKeyStore(this._root, protect: static _ => throw new IOException("protect failed")));

        _ = await Assert.ThrowsAsync<IOException>(async () => await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(File.Exists(this.KeyFile));
        Assert.False(File.Exists(this.KeyFile + ".tmp"));
        string dir = Path.GetDirectoryName(this.KeyFile)!;
        Assert.True(!Directory.Exists(dir) || Directory.GetFiles(dir).Length == 0);
    }

    private FileScopeKeyStore Rewrapping(FakeProtector fake, Func<TimeSpan, CancellationToken, Task>? delay = null)
        => Unlocked(new FileScopeKeyStore(
            this._root,
            protect: key => fake.Protect(key, SecretPurpose.DatabaseKey),
            unprotect: stored => fake.Unprotect(stored, SecretPurpose.DatabaseKey, out _),
            retryDelay: delay,
            isCurrentFormat: stored => fake.IsCurrent(stored, SecretPurpose.DatabaseKey)));

    // As a session whose server gave its value.
    private static FileScopeKeyStore Unlocked(FileScopeKeyStore store, string scopeKey = ScopeKey)
    {
        _ = store.Unlock(scopeKey, LocalDataKey.Share);
        return store;
    }

    [Fact]
    public async Task Rewrap_LegacyKey_KeepsKeyValue_AndExistingEncryptedDatabaseStillOpens()
    {
        byte[] legacyKey = await this.WriteKeyAsync().ConfigureAwait(true);
        string dbPath = Path.Combine(this._root, ScopeKey, "workspace.db");
        SqliteLocalWorkspaceStore db = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, dbPath, databaseKey: legacyKey).ConfigureAwait(true);
        await using (db.ConfigureAwait(true))
        {
            await db.UpsertRoomAsync(new ConversationRoomItem
            {
                RoomId = Guid.NewGuid(),
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Rewrap-Room",
                LastActivityAtUtc = DateTimeOffset.UtcNow,
            }).ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        Assert.Equal(32, new FileInfo(this.KeyFile).Length);
        FileScopeKeyStore store = this.Rewrapping(new FakeProtector());

        bool rewrapped = await store.RewrapAsync(ScopeKey).ConfigureAwait(true);
        byte[] after = await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.True(rewrapped);
        Assert.Equal(legacyKey, after);
        byte[] onDisk = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        Assert.NotEqual(32, onDisk.Length);
        Assert.Equal(0x89, onDisk[0]);
        SqliteLocalWorkspaceStore reopened = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, dbPath, databaseKey: after).ConfigureAwait(true);
        await using (reopened.ConfigureAwait(true))
        {
            Assert.Equal(["Rewrap-Room"], (await reopened.LoadRoomsAsync().ConfigureAwait(true)).Select(static r => r.Title));
        }

        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task Rewrap_AlreadyCurrent_ReturnsFalse_NoWrite()
    {
        FileScopeKeyStore store = this.Rewrapping(new FakeProtector());
        _ = await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        DateTime stamp = File.GetLastWriteTimeUtc(this.KeyFile);

        bool rewrapped = await store.RewrapAsync(ScopeKey).ConfigureAwait(true);

        Assert.False(rewrapped);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(this.KeyFile));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
    }

    [Fact]
    public async Task Rewrap_VerifyMismatch_LeavesFileUntouched_NoTempLeft()
    {
        _ = await this.WriteKeyAsync().ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true);
        FakeProtector fake = new() { CorruptOnProtect = true };

        bool rewrapped = false;
        try
        {
            rewrapped = await this.Rewrapping(fake).RewrapAsync(ScopeKey).ConfigureAwait(true);
        }
        catch (ScopeKeyUnavailableException)
        {
            // The mismatch is reported as a failure; the assertions below pin that nothing changed.
        }

        Assert.False(rewrapped);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
    }

    [Fact]
    public async Task Rewrap_WhileOtherCreatorHoldsLock_WaitsThenRuns()
    {
        byte[] legacyKey = await this.WriteKeyAsync().ConfigureAwait(true);
        string lockPath = this.KeyFile + ".lock";
#pragma warning disable CA2000 // Disposed by the retry-delay callback, which releases the lock exactly once.
        FileStream held = new(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
#pragma warning restore CA2000
        int waits = 0;
        FileScopeKeyStore store = this.Rewrapping(
            new FakeProtector(),
            async (_, _) =>
            {
                waits++;
                await held.DisposeAsync().ConfigureAwait(false);
            });

        bool rewrapped = await store.RewrapAsync(ScopeKey).ConfigureAwait(true);

        Assert.True(rewrapped);
        Assert.Equal(1, waits);
        Assert.Equal(legacyKey, await store.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true));
    }

    [Fact]
    public async Task Rewrap_DoesNotRunOnPermanentlyUnreadableKey()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(this.KeyFile)!);
        byte[] garbage = SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.SessionVault, RandomNumberGenerator.GetBytes(60));
        await File.WriteAllBytesAsync(this.KeyFile, garbage).ConfigureAwait(true);
        FileScopeKeyStore store = this.Rewrapping(new FakeProtector());

        ScopeKeyUnavailableException ex = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await store.RewrapAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.True(ex.IsPermanent);
        Assert.Equal(garbage, await File.ReadAllBytesAsync(this.KeyFile).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(this.KeyFile)!, "*.tmp"));
    }

    [Fact]
    public async Task GetOrCreate_LegacyKey_IsRewrappedLazilyOnFirstUse_WithSameValue()
    {
        byte[] legacyKey = await this.WriteKeyAsync().ConfigureAwait(true);

        byte[] first = await this.Rewrapping(new FakeProtector()).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(legacyKey, first);
        Assert.NotEqual(32, new FileInfo(this.KeyFile).Length);
    }

    private static byte[] Xor(byte[] data) => [.. data.Select(static b => (byte)(b ^ 0xA5))];

    private sealed class Hook(bool always = false, int failFirst = 0)
    {
        private int _calls;

        public int Calls => this._calls;

        public List<TimeSpan> Delays { get; } = [];

        public byte[] Unprotect(byte[] data)
        {
            this._calls++;
            return always || this._calls <= failFirst ? throw new IOException("transient") : Xor(data);
        }

        public Task DelayAsync(TimeSpan delay, System.Threading.CancellationToken _)
        {
            this.Delays.Add(delay);
            return Task.CompletedTask;
        }
    }
}
