// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>When removed text leaves the disk. Searched without encryption and compression, or a search proves nothing.</summary>
public sealed class StoreCheckpointTests : IDisposable
{
    private const string Secret = StoreChild.RemovedText;

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly StoreFolder _folder = new();
    private readonly FakeTimeProvider _time = new(s_t0);

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("hidden")]
    [InlineData("recalled")]
    [InlineData("cleared")]
    [InlineData("expired")]
    [InlineData("room removed")]
    [InlineData("edited")]
    [InlineData("edited in a replaced page")]
    [InlineData("quote of a message not stored")]
    public async Task RemovedText_IsInNoFileAfterTheCheckpoint(string how)
    {
        DiskLocalWorkspaceStore store = await this.OpenPlainAsync().ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            StoredMessage message = StoreFolder.Message(1, Secret);
            if (how == "expired")
            {
                message = message with { Message = message.Message with { ExpiresAtUtc = s_t0.AddMinutes(1) } };
            }

            if (how == "quote of a message not stored")
            {
                QuoteReplyPreview quote = new(StoreFolder.Id(99), "Invented name", Secret);
                message = StoreFolder.Message(1, "invented reply");
                message = message with { Message = message.Message with { QuoteReply = quote } };
            }

            StoredMessage edited = new(message.Message with { IsEdited = true, Body = "invented new text" }, 2);
            await store.UpsertMessagesAsync(StoreFolder.Room, [message]).ConfigureAwait(true);
            Assert.True(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Secret).ConfigureAwait(true));

            switch (how)
            {
                case "hidden":
                    await store.DeleteMessageAsync(StoreFolder.Room, StoreFolder.Id(1)).ConfigureAwait(true);
                    break;
                case "recalled":
                    _ = await store.UpsertPushedMessageAsync(
                        StoreFolder.Room,
                        new StoredMessage(message.Message with { IsRecalled = true, Body = string.Empty }, 2)).ConfigureAwait(true);
                    break;
                case "cleared":
                    await store.ClearRoomMessagesAsync(StoreFolder.Room, 1).ConfigureAwait(true);
                    break;
                case "expired":
                    // The purge runs with the first write past its interval.
                    _time.Advance(TimeSpan.FromMinutes(16));
                    await store.UpsertMessagesAsync(StoreFolder.Room, []).ConfigureAwait(true);
                    break;
                case "edited":
                    _ = await store.UpsertPushedMessageAsync(StoreFolder.Room, edited).ConfigureAwait(true);
                    break;
                case "edited in a replaced page":
                    await store.ApplyConversationSyncAsync(StoreFolder.Room, [edited], 2, replaceRoomMessages: true).ConfigureAwait(true);
                    break;
                case "quote of a message not stored":
                    await store.DeleteMessageAsync(StoreFolder.Room, StoreFolder.Id(99)).ConfigureAwait(true);
                    break;
                default:
                    await store.RemoveRoomAsync(StoreFolder.Room).ConfigureAwait(true);
                    break;
            }

            await store.CheckpointWhenLeftAsync().ConfigureAwait(true);

            Assert.False(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Secret).ConfigureAwait(true));
        }

        Assert.False(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Secret).ConfigureAwait(true));
    }

    [Fact]
    public async Task RemovedTextThatWentToTheSwapFile_IsInNoFileAfterTheCheckpoint()
    {
        DiskLocalWorkspaceStore store = await this.OpenPlainAsync().ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(1, Secret)]).ConfigureAwait(true);

            // Past the memory the tiered tables may keep: the engine moves rows to its swap file.
            string filler = new('x', 8000);
            for (int page = 0; page < 8; page++)
            {
                await store.UpsertMessagesAsync(
                    StoreFolder.Room, [.. Enumerable.Range(2 + (page * 500), 500).Select(n => StoreFolder.Message(n, filler))]).ConfigureAwait(true);
            }

            string swap = Assert.Single(Directory.GetFiles(_folder.Path_, "*.swp"));
            Assert.True(await HoldsAsync(swap, Secret).ConfigureAwait(true));

            await store.DeleteMessageAsync(StoreFolder.Room, StoreFolder.Id(1)).ConfigureAwait(true);
            await store.CheckpointWhenLeftAsync().ConfigureAwait(true);

            Assert.False(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Secret).ConfigureAwait(true));
        }

        static async Task<bool> HoldsAsync(string file, string text)
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using MemoryStream bytes = new();
            await stream.CopyToAsync(bytes).ConfigureAwait(false);
            return bytes.ToArray().AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;
        }
    }

    [Fact]
    public async Task ARemoval_WaitsNoLongerThanFifteenMinutes()
    {
        DiskLocalWorkspaceStore store = await this.OpenPlainAsync().ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(1, Secret)]).ConfigureAwait(true);
            await store.DeleteMessageAsync(StoreFolder.Room, StoreFolder.Id(1)).ConfigureAwait(true);

            _time.Advance(TimeSpan.FromMinutes(14));
            _ = await store.LoadRoomsAsync().ConfigureAwait(true);
            Assert.Equal(0, store.CheckpointCount);

            _time.Advance(TimeSpan.FromMinutes(1));
            await StoreFolder.UntilAsync(() => store.CheckpointCount == 1).ConfigureAwait(true);

            Assert.False(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Secret).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ARemovalFoundInTheLogAfterAKill_WaitsNoLongerThanFifteenMinutes()
    {
        using (Process writer = StoreChild.Start(StoreChild.Remove, _folder.Path_))
        {
            Assert.Equal(StoreChild.Ready, await writer.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(true));
            writer.Kill();
            await writer.WaitForExitAsync().ConfigureAwait(true);
        }

        Assert.True(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Secret).ConfigureAwait(true));
        DiskLocalWorkspaceStore store = await this.OpenPlainAsync().ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            _time.Advance(TimeSpan.FromMinutes(15));
            await StoreFolder.UntilAsync(() => store.CheckpointCount == 1).ConfigureAwait(true);

            Assert.False(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Secret).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ManyWrites_AreFoldedInAfterAQuietMoment_AndFewAreNot()
    {
        DiskLocalWorkspaceStore store = await this.OpenPlainAsync().ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.FillAsync(store, 100).ConfigureAwait(true);
            await store.CheckpointWhenLeftAsync().ConfigureAwait(true);
            Assert.Equal(0, store.CheckpointCount);

            await StoreFolder.FillAsync(store, 6000).ConfigureAwait(true);
            _time.Advance(TimeSpan.FromSeconds(5));
            await StoreFolder.UntilAsync(() => store.CheckpointCount == 1).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AnErasedName_LeavesTheDiskAtOnce()
    {
        Guid member = Guid.CreateVersion7();
        const string Name = "Invented Erased Name";
        DiskLocalWorkspaceStore store = await this.OpenPlainAsync().ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertMessagesAsync(StoreFolder.Room, [StoreFolder.Message(1, "x") with
            {
                Message = StoreFolder.Message(1, "x").Message with { SenderId = member, SenderName = Name },
            }]).ConfigureAwait(true);
            await store.SaveMemberNamesAsync([new MemberNameEntry(member, string.Empty, IsErased: true)]).ConfigureAwait(true);

            _time.Advance(TimeSpan.FromMilliseconds(1));
            await StoreFolder.UntilAsync(() => store.CheckpointCount >= 1).ConfigureAwait(true);

            Assert.False(await StoreFolder.AnyFileHoldsAsync(_folder.Path_, Name).ConfigureAwait(true));
        }
    }

    private Task<DiskLocalWorkspaceStore> OpenPlainAsync()
        => _folder.OpenAsync(null, new LocalStoreSettings { Time = _time, CompressSnapshots = false });
}
