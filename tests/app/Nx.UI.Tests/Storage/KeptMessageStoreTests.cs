// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Storage;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>Both local stores keep unsent messages whole, in order, until they are removed or their room is.</summary>
public sealed class KeptMessageStoreTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000c002");

    [Fact]
    public async Task TheDatabase_KeepsThemAcrossAReopen()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("nx-kept-");
        string path = Path.Combine(directory.FullName, "workspace.db");
        try
        {
            KeptMessage second = Kept(s_room, 2);
            SqliteLocalWorkspaceStore db = await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", path).ConfigureAwait(true);
            await using (db.ConfigureAwait(true))
            {
                await db.SaveKeptMessageAsync(second).ConfigureAwait(true);
                await db.SaveKeptMessageAsync(Kept(s_room, 1)).ConfigureAwait(true);
            }

            SqliteLocalWorkspaceStore reopened = await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", path).ConfigureAwait(true);
            await using (reopened.ConfigureAwait(true))
            {
                await AssertStoreAsync(reopened, second).ConfigureAwait(true);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task TheMemoryStore_BehavesTheSame()
    {
        InMemoryLocalWorkspaceStore store = new();
        await using ConfiguredAsyncDisposable scope = store.ConfigureAwait(true);
        KeptMessage second = Kept(s_room, 2);
        await store.SaveKeptMessageAsync(second).ConfigureAwait(true);
        await store.SaveKeptMessageAsync(Kept(s_room, 1)).ConfigureAwait(true);

        await AssertStoreAsync(store, second).ConfigureAwait(true);
    }

    // "Clear cache" empties the cache directory only. Unsent messages are the member's work and live in the database.
    [Fact]
    public void TheDatabase_IsNotWhereClearCacheDeletes()
    {
        string cache = Path.Combine(ClientStoragePaths.AppDataRootDirectory, "cache") + Path.DirectorySeparatorChar;

        Assert.DoesNotContain(cache, ClientStoragePaths.GetWorkspaceDatabasePath("0123456789abcdef"), StringComparison.Ordinal);
    }

    private static async Task AssertStoreAsync(ILocalWorkspaceStore store, KeptMessage second)
    {
        IReadOnlyList<KeptMessage> loaded = await store.LoadKeptMessagesAsync().ConfigureAwait(true);
        Assert.Equal([1L, 2L], loaded.Select(k => k.Order));
        OutgoingMessage message = loaded[1].Message;
        Assert.Equal(second.Message.ClientMessageId, message.ClientMessageId);
        Assert.Equal(second.Message.MentionIds, message.MentionIds);
        Assert.Equal("u1", Assert.Single(message.ChannelMentions).ProviderUserId);
        Assert.Equal([1, 2, 3], message.File!.Data);
        Assert.Equal(second.Message.Quote, message.Quote);
        Assert.Equal(MessageDeliveryState.NotConfirmed, loaded[1].Row.DeliveryState);
        Assert.True(loaded[1].Row.IsKept);

        await store.RemoveKeptMessageAsync(s_room, second.Message.ClientMessageId).ConfigureAwait(true);
        _ = Assert.Single(await store.LoadKeptMessagesAsync().ConfigureAwait(true));

        await store.SaveKeptMessageAsync(Kept(s_other, 3)).ConfigureAwait(true);
        await store.RemoveRoomAsync(s_room).ConfigureAwait(true);
        Assert.Equal(s_other, Assert.Single(await store.LoadKeptMessagesAsync().ConfigureAwait(true)).Message.RoomId);
    }

    private static KeptMessage Kept(Guid room, long order)
    {
        Guid clientMessageId = Guid.CreateVersion7();
        OutgoingMessage message = new(room, clientMessageId, "nội dung")
        {
            Quote = new QuoteReplyPreview(Guid.CreateVersion7(), "Lan", "trước"),
            MentionIds = [Guid.CreateVersion7()],
            ChannelMentions = [new ChannelMentionWire { ProviderUserId = "u1", Offset = 0, Length = 2 }],
            File = new PickedMediaFile { FileName = "a.txt", ContentType = "text/plain", Data = [1, 2, 3] },
        };
        ChatMessageItem row = new()
        {
            MessageId = clientMessageId,
            ClientMessageId = clientMessageId,
            RoomId = room,
            RoomSeq = 0,
            SenderId = Guid.CreateVersion7(),
            SenderName = "Tôi",
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            Body = message.Body,
            DeliveryState = MessageDeliveryState.NotConfirmed,
            IsKept = true,
        };
        return new KeptMessage(message, row, order);
    }
}
