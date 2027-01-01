// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;

namespace Nx.Shell.Services.Conversations;

/// <summary>Message search and history loading, split out of <see cref="RoomManagementSessionService"/>.</summary>
internal sealed class MessageSearchSessionService
{
    private readonly IChatMessageSocketClient _socket;
    private readonly LocalizationService _loc;
    private readonly IWorkspaceSessionState _state;

    public MessageSearchSessionService(IChatMessageSocketClient socket, LocalizationService localization, IWorkspaceSessionState state)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(state);
        _socket = socket;
        _loc = localization;
        _state = state;
    }

    public async Task<MessageSearchPage> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid? senderMemberId = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int limit = 30,
        MessageSearchCursor? before = null,
        CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<ChatMessageSnapshot> snapshots) = await SocketCallGuard
            .AnsweredAsync(
                () => _socket.SearchRoomMessagesAsync(
                    roomId,
                    query,
                    senderMemberId ?? Guid.Empty,
                    fromUtc?.ToUnixTimeMilliseconds() ?? 0L,
                    toUtc?.ToUnixTimeMilliseconds() ?? 0L,
                    limit,
                    before?.CreatedAtUtc.ToUnixTimeMilliseconds() ?? 0L,
                    before?.MessageId ?? Guid.Empty,
                    ct),
                static status => (status, (IReadOnlyList<ChatMessageSnapshot>)[]),
                ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok)
        {
            return new MessageSearchPage(status, []);
        }

        List<ChatMessageItem> items = new(snapshots.Count);
        for (int i = 0; i < snapshots.Count; i++)
        {
            items.Add(WorkspaceModelMapper.MapMessage(
                snapshots[i],
                _state.Account.MemberId,
                _state.Account.DisplayName,
                _loc));
        }

        return new MessageSearchPage(OpStatus.Ok, items);
    }

    public async Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
        => this.ToHistoryPage(await _socket
            .GetRoomHistoryAsync(roomId, beforeRoomSeq, limit, ct)
            .ConfigureAwait(false));

    public async Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
        => this.ToHistoryPage(await _socket
            .GetRoomHistoryAroundAsync(roomId, messageId, limit, ct)
            .ConfigureAwait(false));

    private RoomHistoryPage ToHistoryPage(RoomHistoryOutcome outcome)
    {
        if (!outcome.IsOk)
        {
            return new RoomHistoryPage(outcome.Status, false, []);
        }

        List<ChatMessageItem> items = new(outcome.Messages.Count);
        for (int i = 0; i < outcome.Messages.Count; i++)
        {
            items.Add(WorkspaceModelMapper.MapMessage(outcome.Messages[i], _state.Account.MemberId, _state.Account.DisplayName, _loc));
        }

        return new RoomHistoryPage(OpStatus.Ok, outcome.HasMore, items) { BeforeRoomSeq = outcome.BeforeRoomSeq };
    }
}
