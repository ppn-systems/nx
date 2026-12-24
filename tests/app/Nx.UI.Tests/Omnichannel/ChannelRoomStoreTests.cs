// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Services.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Direct tests of <see cref="ChannelRoomStore"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "In-memory stores hold no unmanaged resources.")]
public sealed class ChannelRoomStoreTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_tag = Guid.Parse("01930000-0000-7000-8000-00000000e0e1");

    [Fact]
    public async Task UpdateAsync_UnknownRoom_DoesNothing()
    {
        LoggedWorkspaceStore store = new();
        List<string> log = [];
        store.Sink = log.Add;
        ChannelRoomStore rooms = new(store);

        await rooms.UpdateAsync(s_a, r => r with { Title = "x" }, CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(log);
        Assert.False(rooms.Contains(s_a));
    }

    [Fact]
    public async Task UpdateAsync_WritesStoreAfterMemory()
    {
        LoggedWorkspaceStore store = new();
        ChannelRoomStore rooms = new(store);
        _ = rooms.Restore(Room(s_a));

        await rooms.UpdateAsync(s_a, r => r with { Title = "Mới" }, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("Mới", rooms[s_a].Title);
        Assert.Equal("Mới", Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).Title);
    }

    [Fact]
    public async Task UpdateAsync_StoreThrows_IsSwallowed()
    {
        LoggedWorkspaceStore store = new() { ThrowOnUpsertRoom = true };
        ChannelRoomStore rooms = new(store);
        _ = rooms.Restore(Room(s_a));

        await rooms.UpdateAsync(s_a, r => r with { Title = "Mới" }, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("Mới", rooms[s_a].Title);
    }

    [Fact]
    public async Task UpdateAsync_Cancellation_Propagates()
    {
        LoggedWorkspaceStore store = new() { CancelOnUpsertRoom = true };
        ChannelRoomStore rooms = new(store);
        _ = rooms.Restore(Room(s_a));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => rooms.UpdateAsync(s_a, r => r, CancellationToken.None)).ConfigureAwait(true);
    }

    [Fact]
    public async Task PersistAsync_StoreThrows_IsSwallowed()
    {
        LoggedWorkspaceStore store = new() { ThrowOnUpsertRoom = true };
        ChannelRoomStore rooms = new(store);

        await rooms.PersistAsync(Room(s_a)).ConfigureAwait(true);

        Assert.Empty(await store.LoadRoomsAsync().ConfigureAwait(true));
    }

    [Fact]
    public void Indexer_Missing_ThrowsKeyNotFound()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());

        _ = Assert.Throws<KeyNotFoundException>(() => rooms[s_a]);
        Assert.False(rooms.TryGet(s_a, out ConversationRoomItem? room));
        Assert.Null(room);
    }

    [Fact]
    public void Entries_IsLive_SeesAWriteMadeWhileEnumerating()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());
        _ = rooms.Restore(Room(s_a));

        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in rooms.Entries)
        {
            _ = rooms.Restore(pair.Value with { Title = "changed" });
            _ = rooms.Restore(Room(s_b));
        }

        Assert.Equal("changed", rooms[s_a].Title);
        Assert.True(rooms.Contains(s_b));
        Assert.Equal(2, rooms.Entries.Count());
    }

    [Fact]
    public void ApplyTags_KnownRoom_RewritesTags_UnknownRoomIsIgnored()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());
        _ = rooms.Restore(Room(s_a));

        rooms.ApplyTags(s_a, tags => [.. tags, s_tag]);
        rooms.ApplyTags(s_b, tags => [.. tags, s_tag]);

        Assert.Equal([s_tag], rooms[s_a].ChannelTagIds);
        Assert.False(rooms.Contains(s_b));
    }

    [Fact]
    public void RoomIdsOfTag_ReturnsOnlyRoomsCarryingTheTag()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());
        _ = rooms.Restore(Room(s_a) with { ChannelTagIds = [s_tag] });
        _ = rooms.Restore(Room(s_b));

        Assert.Equal([s_a], rooms.RoomIdsOfTag(s_tag));
        Assert.Empty(rooms.RoomIdsOfTag(Guid.NewGuid()));
    }

    [Fact]
    public void RaiseRoomChanged_WithSubscriber_RaisesOnTheCallingThread()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());
        ConversationRoomItem? seen = null;
        int thread = 0;
        rooms.RoomChanged += r =>
        {
            seen = r;
            thread = Environment.CurrentManagedThreadId;
        };

        rooms.RaiseRoomChanged(Room(s_a));

        Assert.Equal(s_a, seen?.RoomId);
        Assert.Equal(Environment.CurrentManagedThreadId, thread);
    }

    [Fact]
    public void RaiseRoomChanged_NoSubscriber_DoesNotThrow()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());

        Assert.Null(Record.Exception(() => rooms.RaiseRoomChanged(Room(s_a))));
    }

    [Fact]
    public void Clear_RemovesEveryRoom()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());
        _ = rooms.Restore(Room(s_a));

        rooms.Clear();

        Assert.Empty(rooms.Entries);
    }

    [Fact]
    public void MarkRead_BelowTheLoadedHead_KeepsWhatIsAboveIt_AndNeverLowersTheReadPosition()
    {
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());
        _ = rooms.Restore(Room(s_a) with { LastSeq = 10, LastReadSeq = 4, UnreadCount = 6 });
        _ = rooms.NoteCustomerMessage(s_a, 11);

        _ = rooms.MarkRead(s_a, 8);
        Assert.Equal((3, 8L), (rooms[s_a].UnreadCount, rooms[s_a].LastReadSeq));

        _ = rooms.MarkRead(s_a, 2);
        Assert.Equal((3, 8L), (rooms[s_a].UnreadCount, rooms[s_a].LastReadSeq));
    }

    internal static ConversationRoomItem Room(Guid id)
        => new()
        {
            RoomId = id,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "Khách",
            ChannelContactId = ChannelSnapshots.Contact,
            ChannelAccountId = ChannelSnapshots.Account,
        };
}
