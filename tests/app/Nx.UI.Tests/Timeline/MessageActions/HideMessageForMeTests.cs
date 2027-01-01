// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Rooms;
using Nx.Shell.Services.Storage;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

/// <summary>Server-backed "delete for me": local store removal, ViewModel ordering and session plumbing.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class HideMessageForMeTests
{
    private const string ScopeKey = "0123456789abcdef";

    private static ChatMessageItem Message(Guid room, Guid id, long seq)
        => new() { MessageId = id, RoomId = room, RoomSeq = seq, SenderId = Guid.NewGuid(), SenderName = "An", Body = "hi " + seq, CreatedAtUtc = DateTimeOffset.UtcNow };

    [Fact]
    public async Task DeleteMessageAsync_BothStores_RemoveExactlyOne_AndKeepModSeq()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nx-hide-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "scope", "workspace.db");
        Guid room = Guid.NewGuid();
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        StoredMessage[] rows = [.. ids.Select((id, i) => new StoredMessage(Message(room, id, i + 1), i + 1))];
        try
        {
            SqliteLocalWorkspaceStore sqlite = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (sqlite.ConfigureAwait(true))
            {
                await sqlite.UpsertMessagesAsync(room, rows).ConfigureAwait(true);
                await sqlite.SeedCursorAsync(room, 3).ConfigureAwait(true);
                await sqlite.SetSavedAttachmentPathAsync(ids[1], "/tmp/x").ConfigureAwait(true);
                await sqlite.DeleteMessageAsync(room, ids[1]).ConfigureAwait(true);
                await sqlite.DeleteMessageAsync(room, Guid.NewGuid()).ConfigureAwait(true);
            }

            sqlite = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (sqlite.ConfigureAwait(true))
            {
                Assert.Equal([ids[0], ids[2]], (await sqlite.LoadMessagesAsync(room, 50).ConfigureAwait(true)).Select(static m => m.MessageId));
                Assert.Equal(3L, await sqlite.GetHighestModSeqAsync(room).ConfigureAwait(true));
                Assert.False((await sqlite.LoadSavedAttachmentPathsAsync().ConfigureAwait(true)).ContainsKey(ids[1]));
            }

            InMemoryLocalWorkspaceStore memory = new(ScopeKey);
            await using (memory.ConfigureAwait(true))
            {
                await memory.UpsertMessagesAsync(room, rows).ConfigureAwait(true);
                await memory.SeedCursorAsync(room, 3).ConfigureAwait(true);
                await memory.DeleteMessageAsync(room, ids[1]).ConfigureAwait(true);
                await memory.DeleteMessageAsync(room, Guid.NewGuid()).ConfigureAwait(true);
                Assert.Equal([ids[0], ids[2]], (await memory.LoadMessagesAsync(room, 50).ConfigureAwait(true)).Select(static m => m.MessageId));
                Assert.Equal(3L, await memory.GetHighestModSeqAsync(room).ConfigureAwait(true));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task DeleteForMeCommand_RemovesEntryOnlyAfterOk_AndKeepsItOnNotFound()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                MessageEntryViewModel[] entries = [.. ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Where(static m => m.DeleteForMeCommand is not null)];
                Assert.True(entries.Length >= 2);

                // The session no longer knows this message, so it answers NotFound and the entry must stay visible.
                MessageEntryViewModel stale = entries[0];
                Assert.Equal(OpStatus.Ok, await session.HideMessageForMeAsync(ws.Room.ActiveRoomId, stale.MessageId).ConfigureAwait(true));
                stale.DeleteForMeCommand!.Execute(null);
                Assert.Contains(ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), m => m.MessageId == stale.MessageId);

                MessageEntryViewModel live = entries[1];
                live.DeleteForMeCommand!.Execute(null);
                Assert.DoesNotContain(ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), m => m.MessageId == live.MessageId);
            }
        }
    }

    [Fact]
    public async Task SessionService_DeletesLocalRowOnlyOnOk()
    {
        Guid room = SessionHarness.Room;
        Guid ok = Guid.NewGuid();
        Guid denied = Guid.NewGuid();
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Messages.HideMessageForMeAsync(room, ok, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = socket.Messages.HideMessageForMeAsync(room, denied, Arg.Any<CancellationToken>()).Returns(OpStatus.NotFound);
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        await store.UpsertMessagesAsync(room, [new StoredMessage(Message(room, ok, 1), 1), new StoredMessage(Message(room, denied, 2), 2)]).ConfigureAwait(true);
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        RoomManagementSessionService service = new(socket.Rooms, socket.Messages, socket.ChannelMessages, transfer, new LocalizationService(), TimeProvider.System, new FakeWorkspaceSessionState(), new ChannelRoomStore(store), store, static (_, _) => { });

        Assert.Equal(OpStatus.NotFound, await service.HideMessageForMeAsync(room, denied).ConfigureAwait(true));
        Assert.Equal(2, (await store.LoadMessagesAsync(room, 50).ConfigureAwait(true)).Count);

        Assert.Equal(OpStatus.Ok, await service.HideMessageForMeAsync(room, ok).ConfigureAwait(true));
        Assert.Equal([denied], (await store.LoadMessagesAsync(room, 50).ConfigureAwait(true)).Select(static m => m.MessageId));
    }

    [Fact]
    public async Task SessionService_OmnichannelRoom_NeverCallsSocket()
    {
        Guid room = Guid.NewGuid();
        ISocketSession socket = Substitute.For<ISocketSession>();
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        ChannelRoomStore channels = new(store);
        _ = channels.Restore(new ConversationRoomItem { RoomId = room, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.Direct, Title = "Zalo" });
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        RoomManagementSessionService service = new(socket.Rooms, socket.Messages, socket.ChannelMessages, transfer, new LocalizationService(), TimeProvider.System, new FakeWorkspaceSessionState(), channels, store, static (_, _) => { });

        Assert.Equal(OpStatus.Ok, await service.HideMessageForMeAsync(room, Guid.NewGuid()).ConfigureAwait(true));

        _ = socket.Messages.DidNotReceiveWithAnyArgs().HideMessageForMeAsync(default, default, default);
    }
}
