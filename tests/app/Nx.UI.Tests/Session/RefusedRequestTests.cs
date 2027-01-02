// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Tests.Omnichannel;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Conversations;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>A request the server rejects comes back as a refusal, so a screen can say why.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RefusedRequestTests
{
    [Fact]
    public async Task ARejectedLabelRequest_IsARefusalWithItsStatus()
    {
        IConversationLabelSocketClient socket = Substitute.For<IConversationLabelSocketClient>();
        _ = socket.UpsertConversationLabelAsync(default, default!, default, default, default!, default)
            .ThrowsAsyncForAnyArgs(new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0));
        ConversationLabelSessionService service = new(socket, Substitute.For<ILocalWorkspaceStore>());

        Assert.Equal((OpStatus.Forbidden, null), await service.UpsertLabelAsync(Guid.Empty, "VIP", 0, 0, [], CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task ARejectedSessionRequest_IsARefusalWithItsStatus()
    {
        SessionHarness harness = new([]);
        await using (harness.Session.ConfigureAwait(true))
        {
            ISocketSession socket = harness.Socket;
            RequestRejectedException rejected = new(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);
            _ = socket.Contacts.SendFriendRequestAsync(default, default!, default!, default).ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Members.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default, default)
                .ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Storage.RequestObjectUploadTicketAsync(default, default, default!, default!, default, default, default, default)
                .ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Rooms.UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default, default)
                .ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Rooms.OpenDirectRoomAsync(default, default).ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Messages.MarkRoomReadAsync(default, default, default).ThrowsAsyncForAnyArgs(rejected);
            SocketWorkspaceSession session = harness.Session;
            PickedMediaFile file = new() { FileName = "a.png", ContentType = "image/png", Data = [1] };

            Assert.Equal(OpStatus.Forbidden, (await session.Contacts.SendFriendRequestAsync(Guid.CreateVersion7(), "Hi", "chat").ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await session.Profile.UpdateOwnProfileAsync("Me", "", default, 1, 1, 2000, "", Guid.Empty, Guid.Empty).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await session.Profile.UploadProfileImageAsync(StorageObjectPurpose.UserAvatar, file).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await session.RoomBoard.UpsertRoomBoardItemAsync(Guid.Empty, SessionHarness.Room, default, "T", "", null, true).ConfigureAwait(true)).Status);
            Assert.Null(await session.RoomDirectory.OpenDirectConversationAsync(SessionHarness.Other).ConfigureAwait(true));
            Assert.Equal(OpStatus.Forbidden, await session.MarkReadAsync(SessionHarness.Room, 1).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARejectedMenuOrContactRequest_IsARefusal_AndAnUnansweredOneThrows(bool timesOut)
    {
        SessionHarness harness = new([]);
        await using (harness.Session.ConfigureAwait(true))
        {
            ISocketSession socket = harness.Socket;
            Exception failure = timesOut
                ? new TimeoutException()
                : new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);
            _ = socket.Messages.EditMessageAsync(default, default, default!, default).ThrowsAsyncForAnyArgs(failure);
            _ = socket.Messages.RecallMessageAsync(default, default, default).ThrowsAsyncForAnyArgs(failure);
            _ = socket.Messages.HideMessageForMeAsync(default, default, default).ThrowsAsyncForAnyArgs(failure);
            _ = socket.Messages.SetMessagePinnedAsync(default, default, default, default).ThrowsAsyncForAnyArgs(failure);
            _ = socket.Contacts.RemoveFriendAsync(default, default).ThrowsAsyncForAnyArgs(failure);
            _ = socket.Contacts.RespondRoomInvitationAsync(default, default, default).ThrowsAsyncForAnyArgs(failure);
            _ = socket.Conversations.SetConversationAssigneesAsync(default, default!, default).ThrowsAsyncForAnyArgs(failure);
            _ = socket.Oversee.ListOverseeRoomsAsync(default, default, default).ThrowsAsyncForAnyArgs(failure);
            SocketWorkspaceSession session = harness.Session;
            Guid room = SessionHarness.Room;
            Guid message = Guid.CreateVersion7();
            Func<Task<OpStatus>>[] calls =
            [
                () => session.MessageActions.EditMessageAsync(room, message, "x"),
                () => session.MessageActions.RecallMessageAsync(room, message),
                () => session.MessageActions.HideMessageForMeAsync(room, message),
                () => session.MessageActions.SetMessagePinnedAsync(room, message, true),
                () => session.Contacts.RemoveFriendAsync(SessionHarness.Other),
                () => session.Contacts.RespondRoomInvitationAsync(message, true),
                async () => (await session.CustomerConversations.SetOmnichannelAssigneesAsync(room, []).ConfigureAwait(true)).Status,
                async () => (await session.Oversee.ListRoomsAsync(Guid.Empty).ConfigureAwait(true)).Status,
            ];

            foreach (Func<Task<OpStatus>> call in calls)
            {
                if (timesOut)
                {
                    _ = await Assert.ThrowsAsync<TimeoutException>(call).ConfigureAwait(true);
                }
                else
                {
                    Assert.Equal(OpStatus.Forbidden, await call().ConfigureAwait(true));
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARejectedMerge_IsARefusal_AndAnUnansweredOneThrows(bool timesOut)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Exception failure = timesOut
            ? new TimeoutException()
            : new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);
        _ = socket.ChannelContacts.MergeChannelContactsAsync(default, default!, default).ThrowsAsyncForAnyArgs(failure);
        ChannelRoomStore rooms = new(new LoggedWorkspaceStore());
        Guid room = SessionHarness.Room;
        _ = rooms.Restore(ChannelRoomStoreTests.Room(room) with { ChannelContactId = SessionHarness.Other });
        FakeWorkspaceSessionState state = new()
        {
            OmnichannelPermissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign),
        };
        ChannelContactSessionService service = new(socket.ChannelContacts, state, rooms);
        Task<OpStatus> Merge() => service.MergeOmnichannelCustomersAsync(room, [Guid.CreateVersion7()], CancellationToken.None);

        if (timesOut)
        {
            _ = await Assert.ThrowsAsync<TimeoutException>(Merge).ConfigureAwait(true);
        }
        else
        {
            Assert.Equal(OpStatus.Forbidden, await Merge().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ARateLimitedMutation_IsARefusalWithItsStatus()
    {
        SessionHarness harness = new([]);
        await using (harness.Session.ConfigureAwait(true))
        {
            ISocketSession socket = harness.Socket;
            RequestRejectedException limited = new(ProtocolReason.RATE_LIMITED, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);
            _ = socket.Rooms.AddRoomMembersAsync(default, default!, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Rooms.RemoveRoomMemberAsync(default, default, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Rooms.SetRoomMemberRoleAsync(default, default, default, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Rooms.LeaveRoomAsync(default, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Rooms.DeleteRoomAsync(default, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Rooms.ClearRoomHistoryAsync(default, default, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Rooms.DeleteRoomBoardItemAsync(default, default, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Contacts.RespondFriendRequestAsync(default, default, default).ThrowsAsyncForAnyArgs(limited);
            _ = socket.Contacts.CancelFriendRequestAsync(default, default).ThrowsAsyncForAnyArgs(limited);
            SocketWorkspaceSession session = harness.Session;
            Guid room = SessionHarness.Room;
            Guid member = SessionHarness.Other;

            OpStatus[] statuses =
            [
                await session.RoomManagement.AddRoomMembersAsync(room, [member]).ConfigureAwait(true),
                await session.RoomManagement.RemoveRoomMemberAsync(room, member).ConfigureAwait(true),
                await session.RoomManagement.SetRoomMemberRoleAsync(room, member, default).ConfigureAwait(true),
                await session.RoomPreferences.LeaveRoomAsync(room).ConfigureAwait(true),
                await session.RoomManagement.DeleteRoomAsync(room).ConfigureAwait(true),
                await session.RoomPreferences.ClearRoomHistoryAsync(room, 1).ConfigureAwait(true),
                await session.RoomBoard.DeleteRoomBoardItemAsync(room, member).ConfigureAwait(true),
                await session.Contacts.RespondFriendRequestAsync(member, accept: true).ConfigureAwait(true),
                await session.Contacts.CancelFriendRequestAsync(member).ConfigureAwait(true),
            ];

            Assert.All(statuses, static status => Assert.Equal(OpStatus.RateLimited, status));
        }
    }
}

