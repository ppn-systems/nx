// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Conversations;
using Nx.Socket.Abstractions;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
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

        Assert.Equal((OpStatus.Forbidden, null), await service.UpsertAsync(Guid.Empty, "VIP", 0, 0, [], CancellationToken.None).ConfigureAwait(true));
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
            _ = socket.Storage.RequestObjectUploadAsync(default, default, default!, default!, default, default, default, default)
                .ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Rooms.UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default, default)
                .ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Rooms.OpenDirectRoomAsync(default, default).ThrowsAsyncForAnyArgs(rejected);
            _ = socket.Messages.MarkRoomReadAsync(default, default, default).ThrowsAsyncForAnyArgs(rejected);
            SocketWorkspaceSession session = harness.Session;
            PickedMediaFile file = new() { FileName = "a.png", ContentType = "image/png", Data = [1] };

            Assert.Equal(OpStatus.Forbidden, (await session.SendFriendRequestAsync(Guid.CreateVersion7(), "Hi", "chat").ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await session.UpdateOwnProfileAsync("Me", "", default, 1, 1, 2000, "", Guid.Empty, Guid.Empty).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await session.UploadProfileImageAsync(StorageObjectPurpose.UserAvatar, file).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await session.UpsertRoomBoardItemAsync(Guid.Empty, SessionHarness.Room, default, "T", "", null, true).ConfigureAwait(true)).Status);
            Assert.Null(await session.OpenDirectConversationAsync(SessionHarness.Other).ConfigureAwait(true));
            Assert.Equal(OpStatus.Forbidden, await session.MarkReadAsync(SessionHarness.Room, 1).ConfigureAwait(true));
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
                await session.AddRoomMembersAsync(room, [member]).ConfigureAwait(true),
                await session.RemoveRoomMemberAsync(room, member).ConfigureAwait(true),
                await session.SetRoomMemberRoleAsync(room, member, default).ConfigureAwait(true),
                await session.LeaveRoomAsync(room).ConfigureAwait(true),
                await session.DeleteRoomAsync(room).ConfigureAwait(true),
                await session.ClearRoomHistoryAsync(room, 1).ConfigureAwait(true),
                await session.DeleteRoomBoardItemAsync(room, member).ConfigureAwait(true),
                await session.RespondFriendRequestAsync(member, accept: true).ConfigureAwait(true),
                await session.CancelFriendRequestAsync(member).ConfigureAwait(true),
            ];

            Assert.All(statuses, static status => Assert.Equal(OpStatus.RateLimited, status));
        }
    }
}

