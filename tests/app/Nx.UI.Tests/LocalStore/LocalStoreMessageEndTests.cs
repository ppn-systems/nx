// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Timeline;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>A stored message ends when the message says so, whoever wrote its row.</summary>
[SuppressMessage("Design", "CA1001", Justification = "DisposeAsync of IAsyncLifetime disposes the folder.")]
public sealed class LocalStoreMessageEndTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";
    private const string Like = "\U0001F44D";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_end = s_t0.AddHours(1).AddMilliseconds(123);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000ed01");

    private readonly TempFolder _temp = new("nx-ws-");
    private readonly FakeTimeProvider _time = new(s_t0);
    private readonly List<ILocalWorkspaceStore> _stores = [];

    private string DbPath => Path.Combine(_temp.Path, "scope", "workspace.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ILocalWorkspaceStore store in _stores)
        {
            await store.DisposeAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisappearingMessages_ReactedTo_AreGoneAfterTheirEnd(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        ISocketSession socket = Substitute.For<ISocketSession>();
        Guid mine = Guid.CreateVersion7();
        _ = socket.Messages.SendMessageAsync(s_room, Arg.Any<Guid>(), "mine", null, Arg.Any<Guid[]?>(), false, null, Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, mine, 3, s_t0.ToUnixTimeMilliseconds()));
        _ = socket.Messages.SetReactionAsync(s_room, Arg.Any<Guid>(), Like, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        FakeWorkspaceSessionState state = new();
        ChatMessageSendService send = new(socket.Messages, socket.ChannelMessages, store, _time, state, new ChannelRoomStore(store));

        // The reply to a send names no end: the row waits for the next sync.
        ChatMessageItem sent = await send.SendInternalAsync(s_room, Guid.CreateVersion7(), "mine", null, false, [], false, default).ConfigureAwait(true);
        Assert.Null(sent.ExpiresAtUtc);

        ChatMessageSnapshot text = Snapshot(Guid.CreateVersion7(), 1, 1, s_end);
        ChatMessageSnapshot file = Snapshot(Guid.CreateVersion7(), 2, 2, s_end) with
        {
            AttachmentObjectId = Guid.CreateVersion7(),
            AttachmentFileName = "tep-gia.txt",
            AttachmentContentType = "text/plain",
            AttachmentSizeBytes = 3,
        };
        ChatMessageSnapshot own = Snapshot(mine, 3, 3, s_end) with { SenderId = state.Account.MemberId };
        ChatMessageSnapshot lasting = Snapshot(Guid.CreateVersion7(), 4, 4, null);
        LocalizationService loc = new();
        await store.ApplyRoomSyncAsync(
            s_room,
            [.. new[] { text, file, own, lasting }.Select(s => WorkspaceModelMapper.MapStoredMessage(s, state.Account.MemberId, "Tôi", loc))],
            replaceRoomMessages: false,
            new RoomRemovals(0, [])).ConfigureAwait(true);

        ChatReactionSessionService reactions = new(socket.Messages, store, 50);
        foreach (ChatMessageSnapshot reacted in new[] { text, file, own, lasting })
        {
            Assert.Equal(OpStatus.Ok, (await reactions.ToggleAsync(s_room, reacted.MessageId, Like, default).ConfigureAwait(true)).Status);
        }

        Assert.Equal(4, (await store.LoadMessagesAsync(s_room, 50).ConfigureAwait(true)).Count(static m => m.Reactions.Count == 1));

        _time.Advance(TimeSpan.FromHours(2));
        if (sqlite)
        {
            store = await this.ReopenAsync(store).ConfigureAwait(true);
            Assert.Equal([Text(lasting.MessageId)], this.Column("SELECT message_id FROM messages"));
        }

        Assert.Equal([lasting.MessageId], (await store.LoadMessagesAsync(s_room, 50).ConfigureAwait(true)).Select(static m => m.MessageId));
        Assert.Equal(4L, await store.GetHighestRoomSeqAsync(s_room).ConfigureAwait(true));
    }

    [Fact]
    public async Task RowsAnEarlierVersionStoredWithoutAnEnd_GetItBack_AndTheEndedOnesLeave()
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite: true).ConfigureAwait(true);
        DateTimeOffset later = s_t0.AddDays(1).AddMilliseconds(7);

        // One more than a batch of the repair, with the row that still has time at the far end of the primary key.
        List<StoredMessage> rows =
        [
            .. Enumerable.Range(1, SqliteLocalWorkspaceStore.TrimBatchSize).Select(i => Row(Number(i), i, s_end)),
            Row(Number(90_000), 90_000, later),
            Row(Number(90_001), 90_001, null),
        ];
        await store.UpsertMessagesAsync(s_room, rows).ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        _ = _stores.Remove(store);

        // What a reaction of the earlier version left: the column says never, the payload says when.
        this.Execute("UPDATE messages SET expires_at_unix_ms = 0");

        _time.Advance(TimeSpan.FromHours(2));
        SqliteLocalWorkspaceStore reopened = (SqliteLocalWorkspaceStore)await this.OpenAsync(sqlite: true).ConfigureAwait(true);

        // Hidden before the repair has run.
        Assert.Equal([90_000L, 90_001L], (await reopened.LoadMessagesAsync(s_room, 1000).ConfigureAwait(true)).Select(static m => m.RoomSeq));

        _time.Advance(SqliteLocalWorkspaceStore.TrimDelay);
        await reopened.Trimming.ConfigureAwait(true);

        Assert.Equal(
            [Text(Number(90_000)) + " " + later.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture), Text(Number(90_001)) + " 0"],
            this.Column("SELECT message_id || ' ' || expires_at_unix_ms FROM messages ORDER BY message_id"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRepair_WalksOnceForAStore_AndAWalkCutShortStartsAgain(bool cutShort)
    {
        SqliteLocalWorkspaceStore first = (SqliteLocalWorkspaceStore)await this.OpenAsync(sqlite: true).ConfigureAwait(true);
        await first.UpsertMessagesAsync(
            s_room,
            [.. Enumerable.Range(1, SqliteLocalWorkspaceStore.TrimBatchSize + 1).Select(i => Row(Number(i), i, s_end))]).ConfigureAwait(true);
        await first.DisposeAsync().ConfigureAwait(true);
        _ = _stores.Remove(first);
        this.Execute("UPDATE messages SET expires_at_unix_ms = 0");

        // Two batches in a whole walk. Closing the store after the first one cuts it short.
        int batches = await this.RepairAsync(cutShort).ConfigureAwait(true);
        Assert.Equal(cutShort ? 1 : 2, batches);
        Assert.Equal(cutShort ? ["1"] : [], this.Column("SELECT CAST(count(*) AS TEXT) FROM messages WHERE expires_at_unix_ms = 0 HAVING count(*) > 0"));

        Assert.Equal(cutShort ? 2 : 0, await this.RepairAsync(cutShort: false).ConfigureAwait(true));
        Assert.Empty(this.Column("SELECT message_id FROM messages WHERE expires_at_unix_ms = 0"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARemovalBelowTheStoredRows_SyncedTwice_ReleasesOnce(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        List<ReleasedFiles> released = [];
        store.FilesReleased += released.Add;
        Guid objectId = Guid.CreateVersion7();
        await store.ApplyConversationSyncAsync(s_room, [Row(Number(5), 5, null)], 10, replaceRoomMessages: false).ConfigureAwait(true);
        StoredMessage removed = new(
            Row(Number(2), 2, null).Message with { RemovedFile = RemovedFileKind.File, RemovedFileObjectId = objectId }, 11);

        await store.ApplyConversationSyncAsync(s_room, [removed], 11, replaceRoomMessages: false).ConfigureAwait(true);
        await store.ApplyConversationSyncAsync(s_room, [removed], 11, replaceRoomMessages: false).ConfigureAwait(true);

        Assert.Equal([objectId], Assert.Single(released).Withdrawn);
        Assert.Equal([5L], (await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).Select(static m => m.RoomSeq));
    }

    private static Guid Number(int n) => Guid.Parse("01930000-0000-7000-8000-" + n.ToString("x12", CultureInfo.InvariantCulture));

    private static string Text(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static StoredMessage Row(Guid id, long seq, DateTimeOffset? end)
        => new(
            new ChatMessageItem
            {
                MessageId = id,
                RoomId = s_room,
                RoomSeq = seq,
                SenderId = Guid.Parse("01930000-0000-7000-8000-00000000ed02"),
                SenderName = "An",
                Body = "m",
                CreatedAtUtc = s_t0,
                ExpiresAtUtc = end,
            },
            seq);

    private static ChatMessageSnapshot Snapshot(Guid id, long roomSeq, long modSeq, DateTimeOffset? end)
        => new(
            id,
            s_room,
            roomSeq,
            modSeq,
            Guid.Parse("01930000-0000-7000-8000-00000000ed02"),
            Guid.Empty,
            MessageKind.User,
            Guid.Empty,
            "hello",
            [],
            false,
            s_t0.ToUnixTimeMilliseconds(),
            0,
            false,
            ExpiresAtUnixMs: end?.ToUnixTimeMilliseconds() ?? 0);

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "DisposeAsync disposes every store.")]
    private async Task<ILocalWorkspaceStore> OpenAsync(bool sqlite)
    {
        ILocalWorkspaceStore store = sqlite
            ? await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, _time).ConfigureAwait(true)
            : new InMemoryLocalWorkspaceStore(ScopeKey, _time);
        _stores.Add(store);
        return store;
    }

    // Opens the store, lets the repair run and closes it again; says how many batches the repair walked.
    private async Task<int> RepairAsync(bool cutShort)
    {
        SqliteLocalWorkspaceStore store = (SqliteLocalWorkspaceStore)await this.OpenAsync(sqlite: true).ConfigureAwait(true);
        int batches = 0;
        Task closing = Task.CompletedTask;
        store.RepairBatchDone = () =>
        {
            batches++;
            if (cutShort)
            {
                closing = store.DisposeAsync().AsTask();
            }
        };
        _time.Advance(SqliteLocalWorkspaceStore.TrimDelay);
        await store.Trimming.ConfigureAwait(true);
        await closing.ConfigureAwait(true);
        await store.DisposeAsync().ConfigureAwait(true);
        _ = _stores.Remove(store);
        return batches;
    }

    private async Task<ILocalWorkspaceStore> ReopenAsync(ILocalWorkspaceStore store)
    {
        await store.DisposeAsync().ConfigureAwait(true);
        _ = _stores.Remove(store);
        return await this.OpenAsync(sqlite: true).ConfigureAwait(true);
    }

    private void Execute(string sql)
    {
        using SqliteConnection raw = new($"Data Source={this.DbPath};Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = sql;
        _ = cmd.ExecuteNonQuery();
    }

    private List<string> Column(string sql)
    {
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = sql;
        using SqliteDataReader reader = cmd.ExecuteReader();
        List<string> values = [];
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
