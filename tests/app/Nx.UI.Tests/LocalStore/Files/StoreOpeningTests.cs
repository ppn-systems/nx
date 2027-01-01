// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Database.Abstractions.Exceptions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>Opening, when the folder is busy, still closing, killed into or of a newer format.</summary>
public sealed class StoreOpeningTests : IDisposable
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(60);

    private static readonly string[] s_storeFiles = ["db.vault", "db.lock", "wal_*.seg", "wal_*.idx", "snap_*.dat"];

    private readonly StoreFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task AStoreAnotherProcessHolds_IsRefused_AndNothingMoves_AndItOpensOnceLetGo()
    {
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        using Process other = StoreChild.Start(StoreChild.Hold, _folder.Path_);
        Assert.Equal(StoreChild.Ready, await other.StandardOutput.ReadLineAsync().WaitAsync(s_patience).ConfigureAwait(true));
        string[] before = _folder.Entries();

        _ = await Assert.ThrowsAnyAsync<IOException>(
            () => _folder.OpenAsync(StoreFolder.Key, new LocalStoreSettings { BusyAttempts = 2 })).ConfigureAwait(true);

        Assert.Equal(before, _folder.Entries());

        // Let go while the opening waits.
        Task<DiskLocalWorkspaceStore> opening = _folder.OpenAsync(StoreFolder.Key, new LocalStoreSettings { BusyAttempts = 200 });
        await other.StandardInput.WriteLineAsync("stop").ConfigureAwait(true);
        await other.StandardInput.FlushAsync().ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await opening.WaitAsync(s_patience).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
        }

        await other.WaitForExitAsync().WaitAsync(s_patience).ConfigureAwait(true);
    }

    [Fact]
    public async Task ASecondSignIn_WhileTheEarlierStoreStillCloses_WaitsForIt_AndHasTheStoreOnDisk()
    {
        DiskLocalWorkspaceStore first = await _folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
        await StoreFolder.FillAsync(first, 3).ConfigureAwait(true);
        using SemaphoreSlim release = new(0);
        Task held = StoreProbe.QueuedAsync(first, () => Assert.True(release.Wait(s_patience)));
        Task closing = first.DisposeAsync().AsTask();

        // One attempt only: waiting for the earlier store does not count as trying a busy folder again.
        Task<DiskLocalWorkspaceStore> second = _folder.OpenAsync(StoreFolder.Key, new LocalStoreSettings { BusyAttempts = 1 });
        await Task.Delay(500).ConfigureAwait(true);
        Assert.False(second.IsCompleted);

        _ = release.Release();
        await Task.WhenAll(held, closing).WaitAsync(s_patience).ConfigureAwait(true);
        DiskLocalWorkspaceStore store = await second.WaitAsync(s_patience).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
        }
    }

    // Killed at once after an answer, when nothing but the write itself can have put it on the disk; and killed inside
    // the next round of writes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProcessKilledWhileWriting_LosesNothingItWasToldWasWritten(bool insideAWrite)
    {
        int acknowledged = 0;
        using (Process writer = StoreChild.Start(StoreChild.Write, _folder.Path_))
        {
            while (acknowledged < 50)
            {
                string? line = await writer.StandardOutput.ReadLineAsync().WaitAsync(s_patience).ConfigureAwait(true);
                acknowledged = int.Parse(Assert.IsType<string>(line), CultureInfo.InvariantCulture);

                if (acknowledged < 50 || insideAWrite)
                {
                    await writer.StandardInput.WriteLineAsync("go").ConfigureAwait(true);
                    await writer.StandardInput.FlushAsync().ConfigureAwait(true);
                }
            }

            writer.Kill();
            await writer.WaitForExitAsync().WaitAsync(s_patience).ConfigureAwait(true);
        }

        DiskLocalWorkspaceStore store = await _folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            IReadOnlyList<ChatMessageItem> messages = await store.LoadMessagesAsync(StoreFolder.Room, 400).ConfigureAwait(true);
            Assert.Superset(Enumerable.Range(1, acknowledged).Select(StoreFolder.Id).ToHashSet(), messages.Select(static m => m.MessageId).ToHashSet());
            IReadOnlyList<KeptMessage> kept = await store.LoadKeptMessagesAsync().ConfigureAwait(true);
            Assert.Superset(Enumerable.Range(1, acknowledged).Select(StoreFolder.Id).ToHashSet(), kept.Select(static k => k.Message.ClientMessageId).ToHashSet());
            string draft = (await store.LoadDraftsAsync().ConfigureAwait(true))[StoreFolder.Room].Text;
            Assert.True(int.Parse(draft.Split(' ')[1], CultureInfo.InvariantCulture) >= acknowledged, draft);
        }

        Assert.Equal(["store-1"], _folder.Entries());
    }

    [Fact]
    public async Task AVaultOfANewerFormat_IsLeftAsItIs()
    {
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        string[] files = [Path.Combine(_folder.Path_, "db.vault"), Path.Combine(_folder.Path_, "db.vault.bak")];
        List<byte[]> written = [];

        // A newer engine writes the vault and its copy. The byte after the four of the magic number is their format.
        foreach (string file in files)
        {
            byte[] bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(true);
            bytes[4]++;
            await File.WriteAllBytesAsync(file, bytes).ConfigureAwait(true);
            written.Add(bytes);
        }

        DatabaseEncryptionException refused = await Assert.ThrowsAsync<DatabaseEncryptionException>(
            () => _folder.OpenAsync(StoreFolder.Key)).ConfigureAwait(true);

        Assert.Equal(DatabaseEncryptionErrorCode.UnsupportedFormatVersion, refused.ErrorCode);
        Assert.Equal(["store-1"], _folder.Entries());
        Assert.Equal(written[0], await File.ReadAllBytesAsync(files[0]).ConfigureAwait(true));
        Assert.Equal(written[1], await File.ReadAllBytesAsync(files[1]).ConfigureAwait(true));
    }

    // Only Windows refuses a file that another program holds without sharing it.
    [Fact]
    public async Task AForeignHandleOnAnyFile_AtOpening_IsNotDamage()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        foreach (string kind in s_storeFiles)
        {
            // Looked up each time: an opening may replace files of the one before.
            foreach (string file in Directory.GetFiles(_folder.Path_, kind))
            {
                using FileStream held = new(file, FileMode.Open, FileAccess.Read, FileShare.None);
                Exception? refused = await Record.ExceptionAsync(async () =>
                {
                    // Opening may pass where the file is not needed for it; then it must work.
                    DiskLocalWorkspaceStore opened = await _folder.OpenAsync(StoreFolder.Key, new LocalStoreSettings { BusyAttempts = 2 }).ConfigureAwait(true);
                    await opened.DisposeAsync().ConfigureAwait(true);
                }).ConfigureAwait(true);
                Assert.True(refused is null or IOException or UnauthorizedAccessException, refused?.GetType().Name);
                Assert.Equal(["store-1"], _folder.Entries());
            }

            DiskLocalWorkspaceStore store = await _folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
            await using (store.ConfigureAwait(true))
            {
                await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task AForeignHandleOnAnyFile_DuringACheckpoint_IsNotDamage()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);
        // The lock file is the open store's own.
        foreach (string kind in s_storeFiles.Where(static k => k != "db.lock"))
        {
            DiskLocalWorkspaceStore store = await _folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
            await using (store.ConfigureAwait(true))
            {
                // A removal waits, so leaving the app makes a checkpoint.
                await store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(1000, "gone")]).ConfigureAwait(true);
                await store.DeleteMessageAsync(StoreFolder.Room, StoreFolder.Id(1000)).ConfigureAwait(true);
                List<FileStream> held = [.. Directory.GetFiles(_folder.Path_, kind)
                    .Select(static f => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))];
                try
                {
                    await store.CheckpointWhenLeftAsync().ConfigureAwait(true);
                }
                finally
                {
                    held.ForEach(static h => h.Dispose());
                }
            }

            Assert.Equal(["store-1"], _folder.Entries());
            DiskLocalWorkspaceStore next = await _folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
            await using (next.ConfigureAwait(true))
            {
                await StoreFolder.AssertDraftAndUnsentAsync(next).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task AClosedStore_HoldsNoFile()
    {
        await _folder.SeedAsync(StoreFolder.Key).ConfigureAwait(true);

        Directory.Delete(_folder.Path_, recursive: true);

        Assert.Empty(_folder.Entries());
    }

    [Fact]
    public async Task AStoredRoom_DoesNotHoldTheCustomersPhoneNumber()
    {
        const string Phone = "0900000000";
        DiskLocalWorkspaceStore store = await _folder.OpenAsync(null).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertRoomAsync(new ConversationRoomItem
            {
                RoomId = StoreFolder.Room,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                Title = "Khach",
                CustomerHandle = Phone,
            }).ConfigureAwait(true);

            Assert.Equal(string.Empty, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).CustomerHandle);
        }

        Assert.False(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Phone).ConfigureAwait(true));
        Assert.True(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, "Khach").ConfigureAwait(true));
    }
}
