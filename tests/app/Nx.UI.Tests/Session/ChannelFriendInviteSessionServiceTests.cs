// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>
/// The one packet an answer sends, the card kept in the stored message, and a stranger mark that the device repeats
/// and keeps across a restart.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold nothing; each store is disposed by its test.")]
public sealed class ChannelFriendInviteSessionServiceTests
{
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000c1");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000c2");
    private static readonly DateTimeOffset s_asked = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    private static ChannelFriendInviteSnapshot Snapshot(ChannelFriendInviteState state)
        => new(state, ChannelFriendInviteNote.None, 1_700_000_000_000, state == ChannelFriendInviteState.Waiting ? 0 : 1_700_000_001_000);

    private static StoredMessage Held(ChannelFriendInviteItem? invite)
        => new(
            new ChatMessageItem
            {
                MessageId = s_message,
                RoomId = s_room,
                RoomSeq = 1,
                SenderId = Guid.Empty,
                SenderName = "A",
                Body = "Cho mình kết bạn",
                FriendInvite = invite,
                ChangeSeq = 7,
            },
            7);

    private static async Task WithStoreAsync(bool disk, Func<ILocalWorkspaceStore, Func<Task<ILocalWorkspaceStore>>, Task> body)
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-friend-invite-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "cache.db");
        ILocalWorkspaceStore store = disk
            ? await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true)
            : new InMemoryLocalWorkspaceStore(ScopeKey);
        try
        {
            // A restart: the database is closed and opened again. The store in memory has nothing to restart.
            await body(store, async () =>
            {
                if (!disk)
                {
                    return store;
                }

                await store.DisposeAsync().ConfigureAwait(true);
                store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
                return store;
            }).ConfigureAwait(true);
        }
        finally
        {
            await store.DisposeAsync().ConfigureAwait(true);
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<ChannelFriendInviteItem?> StoredAsync(ILocalWorkspaceStore store)
        => Assert.Single(await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true)).FriendInvite;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task APushedState_IsStoredWithoutMovingTheCursor_AndAClosedOneStays(bool disk)
        => WithStoreAsync(disk, async (store, restart) =>
        {
            await store.UpsertMessagesAsync(s_room, [Held(ChannelFriendInviteSessionService.Map(Snapshot(ChannelFriendInviteState.Waiting)))]).ConfigureAwait(true);
            long cursor = await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true);
            List<ChannelFriendInviteState> raised = [];
            TaskCompletionSource allRaised = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ChannelFriendInviteSessionService service = new(Substitute.For<IChannelFriendSocketClient>(), store, (_, _, invite) =>
            {
                raised.Add(invite.State);
                if (raised.Count == 3)
                {
                    allRaised.SetResult();
                }
            });

            service.OnChanged(new ChannelFriendInviteChangedSnapshot(s_room, s_message, Snapshot(ChannelFriendInviteState.Accepted)));
            service.OnChanged(new ChannelFriendInviteChangedSnapshot(s_room, s_message, Snapshot(ChannelFriendInviteState.Waiting)));
            service.OnChanged(new ChannelFriendInviteChangedSnapshot(s_room, s_message, Snapshot(ChannelFriendInviteState.NoLongerOpen)));
            await allRaised.Task.WaitAsync(s_patience).ConfigureAwait(true);

            store = await restart().ConfigureAwait(true);
            Assert.Equal(ChannelFriendInviteState.Accepted, (await StoredAsync(store).ConfigureAwait(true))!.State);
            Assert.Equal(cursor, await store.GetHighestModSeqAsync(s_room).ConfigureAwait(true));
            Assert.Equal([ChannelFriendInviteState.Accepted, ChannelFriendInviteState.Waiting, ChannelFriendInviteState.NoLongerOpen], raised);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatesAreRaisedAsTheyArrived_WhenTheFirstWriteEndsLast(bool firstWriteFails)
    {
        // No RunContinuationsAsynchronously: completed off the test's context, what waits on a write runs at once.
        TaskCompletionSource[] writes = [new(), new(), new()];
        int written = 0;
        ILocalWorkspaceStore store = Substitute.For<ILocalWorkspaceStore>();
        _ = store.UpdateFriendInviteAsync(default, default, default!, default).ReturnsForAnyArgs(_ => writes[written++].Task);
        ConcurrentQueue<ChannelFriendInviteState> raised = new();
        TaskCompletionSource allRaised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ChannelFriendInviteSessionService service = new(Substitute.For<IChannelFriendSocketClient>(), store, (_, _, invite) =>
        {
            raised.Enqueue(invite.State);
            if (raised.Count == writes.Length)
            {
                allRaised.SetResult();
            }
        });

        service.OnChanged(new ChannelFriendInviteChangedSnapshot(s_room, s_message, Snapshot(ChannelFriendInviteState.Accepting)));
        service.OnChanged(new ChannelFriendInviteChangedSnapshot(s_room, s_message, Snapshot(ChannelFriendInviteState.Waiting)));
        service.OnChanged(new ChannelFriendInviteChangedSnapshot(s_room, s_message, Snapshot(ChannelFriendInviteState.NoLongerOpen)));
        await Task.Run(() =>
        {
            writes[2].SetResult();
            writes[1].SetResult();
        }).ConfigureAwait(true);
        Assert.Empty(raised);

        if (firstWriteFails)
        {
            writes[0].SetException(new IOException());
        }
        else
        {
            writes[0].SetResult();
        }

        await allRaised.Task.WaitAsync(s_patience).ConfigureAwait(true);
        Assert.Equal([ChannelFriendInviteState.Accepting, ChannelFriendInviteState.Waiting, ChannelFriendInviteState.NoLongerOpen], raised);
    }

    // A row written before cards existed has no such keys at all, which is not the same as an explicit null.
    [Fact]
    public async Task ARowStoredBeforeThereWereCards_StillLoads()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("nx-friend-invite-old-");
        string path = Path.Combine(directory.FullName, "cache.db");
        try
        {
            DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (store.ConfigureAwait(true))
            {
                await store.UpsertMessagesAsync(s_room, [Held(null)]).ConfigureAwait(true);
                await store.ReplaceRoomListAsync([new ConversationRoomItem { RoomId = s_room, Title = "A", Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer }]).ConfigureAwait(true);

                MessageRow message = Assert.Single(await StoreProbe.RowsAsync<MessageRow>(store).ConfigureAwait(true));
                RoomRow room = Assert.Single(await StoreProbe.RowsAsync<RoomRow>(store).ConfigureAwait(true));
                await StoreProbe.WriteAsync(store, w =>
                {
                    w.Put(message with { Payload = Without(message.Payload, "FriendInvite") });
                    w.Put(room with { Payload = Without(room.Payload, "IsCustomerStranger") });
                }).ConfigureAwait(true);
            }

            store = await DiskLocalWorkspaceStore.OpenAsync(ScopeKey, path).ConfigureAwait(true);
            await using (store.ConfigureAwait(true))
            {
                Assert.Null(await StoredAsync(store).ConfigureAwait(true));
                Assert.False(Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).IsCustomerStranger);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static byte[] Without(byte[] payload, string property)
    {
        System.Text.Json.Nodes.JsonObject row = System.Text.Json.Nodes.JsonNode.Parse(payload)!.AsObject();
        _ = row.Remove(property); // A null was never written.
        return System.Text.Encoding.UTF8.GetBytes(row.ToJsonString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheStrangerMark_IsKeptAcrossARestart_AndGoneOnceTheServerSaidSo(bool disk)
        => WithStoreAsync(disk, async (store, restart) =>
        {
            ConversationRoomItem room = new() { RoomId = s_room, Title = "A", Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer, IsCustomerStranger = true };
            await store.ReplaceRoomListAsync([room]).ConfigureAwait(true);
            store = await restart().ConfigureAwait(true);
            Assert.True(Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).IsCustomerStranger);

            await store.ReplaceRoomListAsync([room with { IsCustomerStranger = false }]).ConfigureAwait(true);
            store = await restart().ConfigureAwait(true);
            Assert.False(Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).IsCustomerStranger);
        });

    [Fact]
    public async Task AnAnswer_IsOnePacket_AndWhatItBringsIsStored()
    {
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertMessagesAsync(s_room, [Held(ChannelFriendInviteSessionService.Map(Snapshot(ChannelFriendInviteState.Waiting)))]).ConfigureAwait(true);
            IChannelFriendSocketClient socket = Substitute.For<IChannelFriendSocketClient>();
            _ = socket.AnswerChannelFriendInviteAsync(s_room, s_message, ChannelFriendInviteAnswer.Decline, Arg.Any<CancellationToken>())
                .Returns(new AnswerChannelFriendInviteOutcome(OpStatus.Ok, ChannelFriendRequestRefusal.None, Snapshot(ChannelFriendInviteState.Declining)));
            ChannelFriendInviteSessionService service = new(socket, store, static (_, _, _) => { });

            ChannelFriendInviteReply reply = await service.AnswerAsync(s_room, s_message, ChannelFriendInviteAnswer.Decline, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, reply.Status);
            Assert.Equal(ChannelFriendInviteState.Declining, reply.Invite!.State);
            Assert.Equal(s_asked, reply.Invite.RequestedAtUtc);
            Assert.Equal(ChannelFriendInviteState.Declining, (await StoredAsync(store).ConfigureAwait(true))!.State);
            _ = await socket.ReceivedWithAnyArgs(1).AnswerChannelFriendInviteAsync(default, default, default, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task APacketThatIsNeverAnswered_ReadsAsAFault_AndIsNotSentAgain()
    {
        InMemoryLocalWorkspaceStore store = new(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            IChannelFriendSocketClient socket = Substitute.For<IChannelFriendSocketClient>();
            _ = socket.AnswerChannelFriendInviteAsync(default, default, default, default).ThrowsAsyncForAnyArgs(new TimeoutException());
            ChannelFriendInviteSessionService service = new(socket, store, static (_, _, _) => { });

            ChannelFriendInviteReply reply = await service.AnswerAsync(s_room, s_message, ChannelFriendInviteAnswer.Accept, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal(OpStatus.Fault, reply.Status);
            Assert.Null(reply.Invite);
            _ = await socket.ReceivedWithAnyArgs(1).AnswerChannelFriendInviteAsync(default, default, default, default).ConfigureAwait(true);
        }
    }
}
