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
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Conversations;

/// <summary>Message search and message-window loading, split out of <see cref="RoomManagementSessionService"/>.</summary>
internal sealed class MessageSearchSessionService
{
    private const int WindowLookahead = 20;
    private const int WindowSize = 40;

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

    public async Task<IReadOnlyList<ChatMessageItem>> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid? senderMemberId = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int limit = 30,
        MessageSearchCursor? before = null,
        CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<ChatMessageSnapshot> snapshots) = await _socket
            .SearchRoomMessagesAsync(
                roomId,
                query,
                senderMemberId ?? Guid.Empty,
                fromUtc?.ToUnixTimeMilliseconds() ?? 0L,
                toUtc?.ToUnixTimeMilliseconds() ?? 0L,
                limit,
                before?.CreatedAtUtc.ToUnixTimeMilliseconds() ?? 0L,
                before?.MessageId ?? Guid.Empty,
                ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || snapshots.Count == 0)
        {
            return [];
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

        return items;
    }

    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessageWindowAsync(Guid roomId, long aroundRoomSeq, CancellationToken ct = default)
    {
        // History is "strictly before" a sequence, so ask for a window ending a little after the target.
        RoomHistoryOutcome outcome = await _socket
            .GetRoomHistoryAsync(roomId, aroundRoomSeq + WindowLookahead, WindowSize, ct)
            .ConfigureAwait(false);
        if (!outcome.IsOk || outcome.Messages.Count == 0)
        {
            return [];
        }

        List<ChatMessageItem> items = new(outcome.Messages.Count);
        for (int i = 0; i < outcome.Messages.Count; i++)
        {
            items.Add(WorkspaceModelMapper.MapMessage(outcome.Messages[i], _state.Account.MemberId, _state.Account.DisplayName, _loc));
        }

        return items;
    }
}
