// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Rooms;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>Only the server says that a room is internal; a list read from disk does not.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class RoomKindKnownTests
{
    [Fact]
    public async Task ARoom_IsKnownAsInternalOnlyOnceTheServerAnsweredForIt()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        DiskLocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        RoomSyncSessionService service = new(
            socket.Rooms, socket.Messages, store, new LocalizationService(), TimeProvider.System, new FakeWorkspaceSessionState(), new ChannelRoomStore(store), (_, _) => Task.CompletedTask);
        Guid room = Guid.CreateVersion7();
        _ = socket.Messages.SyncRoomAsync(room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SyncRoomOutcome(OpStatus.Unavailable, false, [])));

        _ = await service.LoadMessagesAsync(room, default).ConfigureAwait(true);

        Assert.False(service.IsInternalRoom(room));

        _ = socket.Messages.SyncRoomAsync(room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SyncRoomOutcome(OpStatus.Ok, false, [])));

        _ = await service.LoadMessagesAsync(room, default).ConfigureAwait(true);

        Assert.True(service.IsInternalRoom(room));
    }
}
