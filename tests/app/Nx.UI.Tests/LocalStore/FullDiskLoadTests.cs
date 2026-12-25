// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>With a full disk the member sees what the server answered, through the session and the real store.</summary>
[SuppressMessage("Reliability", "CA1001:Types that own disposable fields should be disposable", Justification = "DisposeAsync of the lifetime disposes them.")]
public sealed class FullDiskLoadTests : IAsyncLifetime
{
    private const string Scope = "0123456789abcdef";

    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_talk = Guid.Parse("01930000-0000-7000-8000-00000000d002");

    // Long enough that storing it needs new pages.
    private static readonly string s_long = new('x', 20_000);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("nx-full-");
    private readonly List<RoomHistoryRemoval> _removals = [];
    private SqliteLocalWorkspaceStore _store = null!;
    private SessionHarness _harness = null!;

    public async Task InitializeAsync()
    {
        _store = await SqliteLocalWorkspaceStore.OpenAsync(Scope, Path.Combine(_directory.FullName, "workspace.db")).ConfigureAwait(false);
        _harness = new SessionHarness([], store: _store);
        _harness.Session.HistoryRemoved += _removals.Add;
    }

    public async Task DisposeAsync()
    {
        await _harness.Session.DisposeAsync().ConfigureAwait(false);
        await _store.DisposeAsync().ConfigureAwait(false);
        SqliteConnection.ClearAllPools();
        _directory.Delete(true);
    }

    [Fact]
    public async Task TheRoomList_IsTheServersList()
    {
        this.Rooms("cu");
        _ = await _harness.Session.LoadRoomsAsync().ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Rooms(s_long);

        IReadOnlyList<ConversationRoomItem> rooms = await _harness.Session.LoadRoomsAsync().ConfigureAwait(true);

        Assert.Equal(s_long, Assert.Single(rooms).Title);
        Assert.False(_harness.Session.LastRoomListLoadFailed);
        Assert.Equal("cu", Assert.Single(await _store.LoadRoomsAsync().ConfigureAwait(true)).Title);
    }

    [Fact]
    public async Task TheMembers_AreTheServersMembers()
    {
        Guid member = Guid.CreateVersion7();
        _ = _harness.Socket.Rooms.ListRoomMembersAsync(s_room, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, [new RoomMemberSnapshot(member, s_long, RoomMemberRole.Member, Guid.Empty)]));
        DiskCap.Fill(_store);

        (bool answered, IReadOnlyList<ConversationMemberItem> members) = await _harness.Session.ReloadMembersAsync(s_room).ConfigureAwait(true);

        Assert.True(answered);
        Assert.Equal(member, Assert.Single(members).MemberId);
        Assert.Empty(await _store.LoadMembersAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Messages_ShowTheAnswer_WithoutWhatItTakesAway_AndAreStoredOnceThereIsRoom()
    {
        // 1 is cleared, 2 is recalled, 3 is hidden and 4 quotes it.
        this.Answer(Message(1, 1), Message(2, 2), Message(3, 3), Message(4, 4) with { ReplyToMessageId = Id(3) });
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        await this.StoreQuoteAsync(4, 3).ConfigureAwait(true);
        DiskCap.Fill(_store);
        ChatMessageSnapshot recalled = Message(2, 2) with { ModSeq = 5, IsRecalled = true, Body = string.Empty };
        this.Answer(new SyncRoomOutcome(OpStatus.Ok, s_room, false, [recalled, Message(5, 6, s_long)])
        {
            ClearedUpToSeq = 1,
            HiddenMessageIds = [Id(3)],
        });

        IReadOnlyList<ChatMessageItem> shown = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal([Id(2), Id(4), Id(5)], shown.Select(static m => m.MessageId));
        Assert.True(shown[0].IsRecalled);
        Assert.Equal(string.Empty, shown[1].QuoteReply!.Snippet);
        Assert.False(_harness.Session.LastMessageLoadFailed(s_room));
        Assert.Equal(1, Assert.Single(_removals).UpToSeq);
        Assert.Equal(4, await _store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        Assert.Equal(4, (await _store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).Count);

        // Without the server the member still sees what was shown, and nothing taken away comes back.
        this.Answer(new SyncRoomOutcome(OpStatus.Unavailable, s_room, false, []));
        IReadOnlyList<ChatMessageItem> offline = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        Assert.Equal([Id(2), Id(4), Id(5)], offline.Select(static m => m.MessageId));
        Assert.True(offline[0].IsRecalled);
        Assert.Equal(string.Empty, offline[1].QuoteReply!.Snippet);
        Assert.True(_harness.Session.LastMessageLoadFailed(s_room));

        DiskCap.Free(_store);
        this.Answer(new SyncRoomOutcome(OpStatus.Ok, s_room, false, [recalled, Message(5, 6, s_long)])
        {
            ClearedUpToSeq = 1,
            HiddenMessageIds = [Id(3)],
        });
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal([Id(2), Id(4), Id(5)], (await _store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).Select(static m => m.MessageId));
        Assert.Equal(6, await _store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
        _ = await _harness.Socket.Messages.Received().SyncRoomAsync(s_room, 4, Arg.Any<int>(), 1, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Messages_AreTheNewestOfTheLimit_FilledFromOlderStoredOnes()
    {
        this.Answer([.. Enumerable.Range(1, 200).Select(static n => Message(n, n))]);
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        this.Answer(Message(201, 201));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Answer(new SyncRoomOutcome(OpStatus.Ok, s_room, false, [Message(201, 202, s_long)]) { HiddenMessageIds = [Id(100)] });

        IReadOnlyList<ChatMessageItem> shown = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        // 201 are stored and one of them is hidden: the oldest still belongs to the 200.
        Assert.Equal(Enumerable.Range(1, 201).Where(static n => n != 100).Select(static n => (long)n), shown.Select(static m => m.RoomSeq));
        Assert.Equal(201, await _store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task AStoredRowThatCannotBeReadBack_LeavesTheServersRows()
    {
        this.Answer(Message(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        await this.SqlAsync("UPDATE messages SET payload = 'broken'").ConfigureAwait(true);
        this.Answer(Message(2, 2));

        IReadOnlyList<ChatMessageItem> shown = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal([Id(2)], shown.Select(static m => m.MessageId));
        Assert.False(_harness.Session.LastMessageLoadFailed(s_room));
        Assert.Equal(2, await _store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task AStoredCustomerRowThatCannotBeReadBack_LeavesTheServersRows()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 1, Channel(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        await this.SqlAsync("UPDATE messages SET payload = 'broken'").ConfigureAwait(true);
        this.Page(1, false, 2, Channel(2, 2));

        IReadOnlyList<ChatMessageItem> shown = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);

        Assert.Equal([2L], shown.Select(static m => m.RoomSeq));
        Assert.False(_harness.Session.LastMessageLoadFailed(s_talk));
    }

    [Fact]
    public async Task ANewestPage_ReplacesWhatIsStored()
    {
        this.Answer(Message(1, 1), Message(2, 2));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Answer(new SyncRoomOutcome(OpStatus.Ok, s_room, true, [Message(9, 9, s_long)]));

        IReadOnlyList<ChatMessageItem> shown = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal([Id(9)], shown.Select(static m => m.MessageId));
    }

    [Theory]
    [InlineData("room_sync_state")]
    [InlineData("messages")]
    public async Task AStoreThatCannotBeRead_LeavesTheServersRows(string table)
    {
        this.Answer(Message(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        await this.SqlAsync("DROP TABLE " + table).ConfigureAwait(true);
        this.Answer(Message(1, 1), Message(2, 2));

        IReadOnlyList<ChatMessageItem> shown = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal([Id(1), Id(2)], shown.Select(static m => m.MessageId));
        Assert.False(_harness.Session.LastMessageLoadFailed(s_room));
    }

    [Fact]
    public async Task ACustomerConversation_IsReadToItsEnd_AndNoLaterPageIsWritten()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 2, Channel(1, 1), Channel(2, 2));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(2, true, 4, Channel(1, 3) with { IsRecalled = true, Body = string.Empty }, Channel(3, 4) with { Body = s_long });
        _ = _harness.Socket.ChannelMessages.SyncConversationAsync(s_talk, 4, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                // Room again: the later page could be written, and must not be.
                DiskCap.Free(_store);
                return new SyncConversationOutcome(OpStatus.Ok, s_talk, false, 5, [Channel(4, 5)]);
            });

        IReadOnlyList<ChatMessageItem> shown = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);

        Assert.Equal([1L, 2L, 3L, 4L], shown.Select(static m => m.RoomSeq));
        Assert.True(shown[0].IsRecalled);
        Assert.False(_harness.Session.LastMessageLoadFailed(s_talk));
        Assert.Equal(2, await _store.GetHighestModSeqAsync(s_talk).ConfigureAwait(true));

        this.Page(2, false, 5, Channel(1, 3) with { IsRecalled = true, Body = string.Empty }, Channel(3, 4), Channel(4, 5));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> stored = await _store.LoadMessagesAsync(s_talk, 10).ConfigureAwait(true);
        Assert.Equal([1L, 2L, 3L, 4L], stored.Select(static m => m.RoomSeq));
        Assert.True(stored[0].IsRecalled);
        Assert.Equal(5, await _store.GetHighestModSeqAsync(s_talk).ConfigureAwait(true));
    }

    [Fact]
    public async Task ACustomerRecall_DoesNotComeBackWithoutTheServer()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 1, Channel(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(1, false, 3, Channel(1, 2) with { IsRecalled = true, Body = string.Empty }, Channel(2, 3) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        _ = _harness.Socket.ChannelMessages.SyncConversationAsync(s_talk, 1, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<SyncConversationOutcome>(new IOException("offline")));

        IReadOnlyList<ChatMessageItem> offline = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);

        Assert.Equal([1L, 2L], offline.Select(static m => m.RoomSeq));
        Assert.True(offline[0].IsRecalled);
        Assert.True(_harness.Session.LastMessageLoadFailed(s_talk));
    }

    [Fact]
    public async Task RowsANewestPageTookAway_DoNotComeBackWithoutTheServer()
    {
        this.Answer(Message(1, 1), Message(2, 2));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Answer(Message(3, 3, s_long));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        this.Answer(new SyncRoomOutcome(OpStatus.Ok, s_room, true, [Message(9, 9, s_long)]));

        IReadOnlyList<ChatMessageItem> answered = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        this.Answer(new SyncRoomOutcome(OpStatus.Unavailable, s_room, false, []));
        IReadOnlyList<ChatMessageItem> offline = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        IReadOnlyList<ChatMessageItem> cached = await _harness.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal([Id(9)], answered.Select(static m => m.MessageId));
        Assert.Equal([Id(9)], offline.Select(static m => m.MessageId));
        Assert.Equal([Id(9)], cached.Select(static m => m.MessageId));
    }

    [Fact]
    public async Task CustomerRowsANewestPageTookAway_DoNotComeBackWithoutTheServer()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 1, Channel(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Fill(_store);

        // Too far behind: the pages run out and the newest one is asked for.
        for (int page = 1; page <= 5; page++)
        {
            this.Page(page, true, page + 1, Channel(1 + page, 1 + page));
        }

        this.Page(0, false, 20, Channel(9, 20) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        _ = _harness.Socket.ChannelMessages.SyncConversationAsync(s_talk, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<SyncConversationOutcome>(new IOException("offline")));

        IReadOnlyList<ChatMessageItem> offline = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);

        Assert.Equal([9L], offline.Select(static m => m.RoomSeq));
    }

    [Fact]
    public async Task ALaterPartialSync_ForgetsNothingOfAnEarlierOne()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 1, Channel(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(1, true, 2, Channel(2, 2) with { Body = s_long });
        this.Page(2, false, 3, Channel(1, 3) with { IsRecalled = true, Body = string.Empty });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        this.PageFails(2);

        IReadOnlyList<ChatMessageItem> partial = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);

        Assert.Equal([1L, 2L], partial.Select(static m => m.RoomSeq));
        Assert.True(partial[0].IsRecalled);
    }

    // With room again the hide is stored, but the rows it names are only in what was kept.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RowsOnlyOnScreen_GoWhenAnotherDeviceHidesThem(bool roomAgain)
    {
        this.Rooms("cu");
        DiskCap.Fill(_store);
        this.Answer(Message(1, 1, s_long), Message(2, 2, s_long));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        if (roomAgain)
        {
            DiskCap.Free(_store);
        }

        _ = _harness.Socket.Messages.SyncRoomAsync(s_room, long.MaxValue, Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, s_room, false, []) { HiddenMessageIds = [Id(1)] });
        TaskCompletionSource<RoomHistoryRemoval> told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Session.HistoryRemoved += removal => _ = told.TrySetResult(removal);

        _harness.PushRoomList(new ChatRoomListPush(s_room, RoomListChangeKind.HistoryHidden, 0, 0, 0));

        Assert.Contains(Id(1), (await told.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true)).MessageIds);
        this.Answer(new SyncRoomOutcome(OpStatus.Unavailable, s_room, false, []));
        IReadOnlyList<ChatMessageItem> offline = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        Assert.Equal([Id(2)], offline.Select(static m => m.MessageId));
    }

    [Fact]
    public async Task OnTheSameChange_TheServersRowWins_AndWithoutItTheStoredOne()
    {
        this.Answer(Message(1, 1, "luu"));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Answer(Message(1, 1, s_long));

        IReadOnlyList<ChatMessageItem> answered = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        IReadOnlyList<ChatMessageItem> cached = await _harness.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal(s_long, Assert.Single(answered).Body);
        Assert.Equal("luu", Assert.Single(cached).Body);
    }

    [Fact]
    public async Task AChangeStoredSinceTheAnswer_Stands()
    {
        this.Answer(Message(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Answer(Message(1, 2, s_long));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Free(_store);
        ChatMessageItem item = Assert.Single(await _store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
        await _store.UpsertMessagesAsync(s_room, [new StoredMessage(item with { Body = "sau", ModSeq = 3 }, 3, 0)]).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> cached = await _harness.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true);

        Assert.Equal("sau", Assert.Single(cached).Body);
    }

    [Fact]
    public async Task AKeptRowThatHasExpired_TakesTheStoredOneWithIt()
    {
        this.Answer(Message(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Answer(Message(1, 2, s_long) with { ExpiresAtUnixMs = 1 });

        Assert.Empty(await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheCachedLook_ShowsARecallTheStoreDidNotTake()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 1, Channel(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        this.Answer(Message(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(1, false, 3, Channel(1, 2) with { IsRecalled = true, Body = string.Empty }, Channel(2, 3) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        this.Answer(Message(1, 2) with { IsRecalled = true, Body = string.Empty }, Message(2, 3, s_long));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        Assert.True((await _harness.Session.LoadCachedMessagesAsync(s_talk).ConfigureAwait(true))[0].IsRecalled);
        Assert.True((await _harness.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true))[0].IsRecalled);
    }

    [Fact]
    public async Task AGoodWrite_EndsWhatWasKeptOfARoom()
    {
        DiskCap.Fill(_store);
        this.Answer(Message(1, 1, s_long));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        DiskCap.Free(_store);
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);
        await _store.DeleteMessageAsync(s_room, Id(1)).ConfigureAwait(true);

        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task AGoodWrite_EndsWhatWasKeptOfAConversation()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(0, false, 1, Channel(1, 1) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Free(_store);
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        await _store.DeleteMessageAsync(s_talk, Id(1001)).ConfigureAwait(true);

        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_talk).ConfigureAwait(true));
    }

    [Fact]
    public async Task AConversationTakenAwayWhileAnswering_ShowsNothing()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 1, Channel(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        await this.SqlAsync("CREATE TRIGGER keep BEFORE DELETE ON messages BEGIN SELECT RAISE(ABORT, 'no'); END").ConfigureAwait(true);
        this.PageTakenAway(1, Channel(2, 2));

        Assert.Empty(await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true));
    }

    [Fact]
    public async Task NothingIsKept_OfAConversationTakenAwayWhileAnswering()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.PageTakenAway(0, Channel(2, 2) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Free(_store);
        await this.ConversationAsync().ConfigureAwait(true);

        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_talk).ConfigureAwait(true));
    }

    [Fact]
    public async Task APageStoredSince_AlsoLeavesWhatWasKept()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(0, false, 1, Channel(1, 1) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Free(_store);

        // The newest page no longer holds the first message, and the page after it is not reached.
        this.Page(0, true, 2, Channel(2, 2));
        this.PageFails(2);
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);

        Assert.Equal([2L], (await _harness.Session.LoadCachedMessagesAsync(s_talk).ConfigureAwait(true)).Select(static m => m.RoomSeq));
    }

    [Fact]
    public async Task ARemovedConversation_LeavesNothingKept()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(0, false, 1, Channel(1, 1) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Free(_store);
        _harness.PushConversationRemoved(s_talk);
        await this.ConversationAsync().ConfigureAwait(true);

        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_talk).ConfigureAwait(true));
    }

    [Fact]
    public async Task ARefusedConversationList_LeavesNothingKept()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(0, false, 1, Channel(1, 1) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        DiskCap.Free(_store);
        _ = _harness.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Forbidden, []));
        _ = await _harness.Session.LoadRoomsAsync().ConfigureAwait(true);
        await this.ConversationAsync().ConfigureAwait(true);

        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_talk).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(RoomListChangeKind.Left)]
    [InlineData(RoomListChangeKind.RoomDeleted)]
    public async Task ARemovedRoom_LeavesNothingKept(RoomListChangeKind kind)
    {
        DiskCap.Fill(_store);
        this.Answer(Message(1, 1, s_long));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        _harness.PushRoomList(new ChatRoomListPush(s_room, kind, 0, 0, 0));

        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SigningOut_LeavesNothingKept()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        DiskCap.Fill(_store);
        this.Page(0, false, 1, Channel(1, 1) with { Body = s_long });
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        this.Answer(Message(1, 1, s_long));
        _ = await _harness.Session.LoadMessagesAsync(s_room).ConfigureAwait(true);

        await _harness.Session.SignOutAsync().ConfigureAwait(true);

        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_talk).ConfigureAwait(true));
        Assert.Empty(await _harness.Session.LoadCachedMessagesAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task AGoneConversation_ShowsNothing_ThoughItCannotBeRemoved()
    {
        await this.ConversationAsync().ConfigureAwait(true);
        this.Page(0, false, 1, Channel(1, 1));
        _ = await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true);
        await this.SqlAsync("CREATE TRIGGER keep BEFORE DELETE ON messages BEGIN SELECT RAISE(ABORT, 'no'); END").ConfigureAwait(true);
        _ = _harness.Socket.ChannelMessages.SyncConversationAsync(s_talk, 1, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.NotFound, s_talk, false, 0, []));

        Assert.Empty(await _harness.Session.LoadMessagesAsync(s_talk).ConfigureAwait(true));
    }

    [Fact]
    public async Task AnEndedPreview_ThatCannotBeWrittenAway_IsStillNotShown()
    {
        await _store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "phong",
            LastActivityAtUtc = DateTimeOffset.UnixEpoch,
            LastMessagePreview = "bi mat",
            LastMessageExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(2),
        }).ConfigureAwait(true);
        await this.SqlAsync("CREATE TRIGGER keep BEFORE UPDATE ON rooms BEGIN SELECT RAISE(ABORT, 'full'); END").ConfigureAwait(true);
        await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(true);

        ConversationRoomItem room = Assert.Single(await _store.LoadRoomsAsync().ConfigureAwait(true));

        Assert.Equal(string.Empty, room.LastMessagePreview);
    }

    [Fact]
    public async Task AFullPageOfConversations_IsListed_ThoughTheStoreCannotBeRead()
    {
        await this.SqlAsync("DROP TABLE rooms").ConfigureAwait(true);
        ConversationSnapshot[] page = [.. Enumerable.Range(0, 200).Select(static _ => Conversation(Guid.CreateVersion7()))];

        await _harness.SeedChannelRoomsAsync(page).ConfigureAwait(true);

        Assert.False(_harness.Session.LastConversationListLoadFailed);
        Assert.Equal(200, (await _harness.Session.LoadRoomsAsync().ConfigureAwait(true)).Count);
    }

    private static ConversationSnapshot Conversation(Guid id)
        => new(id, Guid.CreateVersion7(), ChannelKind.ZaloPersonal, Guid.CreateVersion7(), "Khach", Guid.Empty, 1, 0, 0, 1_790_000_000_000, "preview", [], []);

    private static Guid Id(int n) => Guid.Parse($"01930000-0000-7000-8000-{n + 0xa000:x12}");

    private static ChatMessageSnapshot Message(int seq, long modSeq, string? body = null)
        => new(Id(seq), s_room, seq, modSeq, Guid.CreateVersion7(), Guid.Empty, MessageKind.User, Guid.Empty, body ?? $"m{seq}", [], false, 1_790_000_000_000 + seq, 0, false);

    private static ChannelMessageSnapshot Channel(int seq, long modSeq)
        => new(
            Id(1000 + seq), s_talk, seq, MessageDirection.Inbound, Guid.Empty, Guid.Empty, $"c{seq}", Guid.Empty, string.Empty, string.Empty, 0,
            DeliveryState.None, 1_790_000_000_000 + seq, Guid.Empty, false, Reaction.None, Reaction.None, ModSeq: modSeq);

    private void Rooms(string name)
        => _ = _harness.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(
            OpStatus.Ok,
            [new ChatRoomSummarySnapshot(s_room, RoomKind.PrivateChannel, name, string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 1, 0, 0, 0)]));

    private void Answer(params ChatMessageSnapshot[] messages) => this.Answer(new SyncRoomOutcome(OpStatus.Ok, s_room, false, messages));

    private void Answer(SyncRoomOutcome outcome)
        => _ = _harness.Socket.Messages.SyncRoomAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(outcome);

    private Task ConversationAsync() => _harness.SeedChannelRoomsAsync(Conversation(s_talk));

    private void Page(long since, bool more, long cursor, params ChannelMessageSnapshot[] messages)
        => _ = _harness.Socket.ChannelMessages.SyncConversationAsync(s_talk, since, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, s_talk, more, cursor, messages));

    private void PageFails(long since)
        => _ = _harness.Socket.ChannelMessages.SyncConversationAsync(s_talk, since, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<SyncConversationOutcome>(new IOException("offline")));

    // The server takes the conversation away while the page is on its way.
    private void PageTakenAway(long since, ChannelMessageSnapshot message)
        => _ = _harness.Socket.ChannelMessages.SyncConversationAsync(s_talk, since, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _harness.PushConversationRemoved(s_talk);
                return new SyncConversationOutcome(OpStatus.Ok, s_talk, false, since + 1, [message]);
            });

    // The store holds the quoted text of a reply this device took in with it.
    private async Task StoreQuoteAsync(int reply, int target)
    {
        ChatMessageItem item = (await _store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).Single(m => m.MessageId == Id(reply));
        await _store.UpsertMessagesAsync(s_room, [new StoredMessage(item with { QuoteReply = new QuoteReplyPreview(Id(target), "An", "trich") }, reply, 0)])
            .ConfigureAwait(true);
    }

    private async Task SqlAsync(string sql)
    {
        SqliteConnection connection = new("Data Source=" + Path.Combine(_directory.FullName, "workspace.db") + ";Pooling=False");
        await using (connection.ConfigureAwait(true))
        {
            await connection.OpenAsync().ConfigureAwait(true);
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
        }
    }
}
