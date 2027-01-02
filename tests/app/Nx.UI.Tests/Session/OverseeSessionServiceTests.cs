// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Rooms;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Oversee;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Closing the oversee listing leaves nothing of it in memory, also of answers that were still out.</summary>
public sealed class OverseeSessionServiceTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f001");
    private readonly IOverseeSocketClient _socket = Substitute.For<IOverseeSocketClient>();
    private readonly OverseeSessionService _service;

    public OverseeSessionServiceTests()
    {
        _service = new(_socket, new FakeWorkspaceSessionState(), new LocalizationService(), new FakeTimeProvider(), static (messages, _, _) => Task.FromResult(messages));
        _ = _socket.ListOverseeRoomsAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(Rooms()));
    }

    [Fact]
    public async Task Close_NoOverseenMessageIsLeft()
    {
        await this.ListAsync().ConfigureAwait(true);
        this.Reads(Task.FromResult(Page(1)));
        _ = await _service.ReadHistoryAsync(s_room, 0, 50, CancellationToken.None).ConfigureAwait(true);

        _service.Close();

        Assert.False(_service.Contains(s_room));
        await this.ListAsync().ConfigureAwait(true);
        this.Reads(Task.FromResult(Page(2)));
        (_, _, IReadOnlyList<ChatMessageItem> messages) = await _service.ReadHistoryAsync(s_room, 0, 50, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal([2L], messages.Select(static m => m.RoomSeq));
    }

    [Fact]
    public async Task Close_ForgetsThatALoadFailed()
    {
        await this.ListAsync().ConfigureAwait(true);
        this.Reads(Task.FromResult(new OverseeHistoryOutcome(OpStatus.Forbidden, false, [])));
        _ = await _service.LoadMessagesAsync(s_room, CancellationToken.None).ConfigureAwait(true);
        Assert.True(_service.LastLoadFailed(s_room));

        _service.Close();

        Assert.False(_service.LastLoadFailed(s_room));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Close_AHistoryAnswerStillOutIsDropped(bool listedAgain)
    {
        await this.ListAsync().ConfigureAwait(true);
        TaskCompletionSource<OverseeHistoryOutcome> late = new();
        this.Reads(late.Task);
        Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> reading = _service.ReadHistoryAsync(s_room, 0, 50, CancellationToken.None);

        _service.Close();
        if (listedAgain)
        {
            await this.ListAsync().ConfigureAwait(true);
        }

        late.SetResult(Page(1));
        (OpStatus status, _, IReadOnlyList<ChatMessageItem> messages) = await reading.ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, status);
        Assert.Empty(messages);
        Assert.Equal(listedAgain, _service.Contains(s_room));
        this.Reads(Task.FromResult(Page(2)));
        (_, _, IReadOnlyList<ChatMessageItem> next) = await _service.ReadHistoryAsync(s_room, 0, 50, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal([2L], next.Select(static m => m.RoomSeq));
    }

    [Fact]
    public async Task Close_AListingAnswerStillOutIsNotRemembered()
    {
        TaskCompletionSource<OverseeRoomsOutcome> late = new();
        _ = _socket.ListOverseeRoomsAsync(s_room, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(late.Task);
        Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> listing = _service.ListRoomsAsync(s_room, 50, CancellationToken.None);

        _service.Close();
        late.SetResult(Rooms());
        (_, _, IReadOnlyList<ConversationRoomItem> rooms) = await listing.ConfigureAwait(true);

        Assert.Empty(rooms);
        Assert.False(_service.Contains(s_room));
    }

    private static OverseeRoomsOutcome Rooms()
        => new(OpStatus.Ok, false, [new OverseeRoomSnapshot(s_room, RoomKind.PublicChannel, "kênh", string.Empty, 2, 1, false)]);

    private static OverseeHistoryOutcome Page(long seq)
        => new(
            OpStatus.Ok,
            false,
            [new ChatMessageSnapshot(Guid.CreateVersion7(), s_room, seq, seq, Guid.CreateVersion7(), Guid.CreateVersion7(), MessageKind.User, Guid.Empty, "chào", [], false, 0, 0, false)]);

    private async Task ListAsync()
        => _ = await _service.ListRoomsAsync(Guid.Empty, 50, CancellationToken.None).ConfigureAwait(true);

    private void Reads(Task<OverseeHistoryOutcome> answer)
        => _ = _socket.ReadOverseeRoomHistoryAsync(s_room, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(answer);
}
