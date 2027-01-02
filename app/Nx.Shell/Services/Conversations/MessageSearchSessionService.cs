// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Conversations;

/// <summary>Message search and history loading over the socket.</summary>
internal sealed class MessageSearchSessionService : IMessageSearchWorkspaceSession
{
    private readonly IChatMessageSocketClient _socket;
    private readonly LocalizationService _loc;
    private readonly IWorkspaceSessionState _state;

    private readonly Func<IReadOnlyList<ChatMessageItem>, bool, CancellationToken, Task<IReadOnlyList<ChatMessageItem>>> _named;
    private readonly Action<Guid, IReadOnlyList<ChatMessageItem>> _noteHistory;

    /// <param name="socket">The chat messages of the connection.</param>
    /// <param name="localization">The texts.</param>
    /// <param name="state">The account.</param>
    /// <param name="named">Names the senders of messages that were just read; the flag waits a moment for them.</param>
    /// <param name="noteHistory">Learns of an older page of a room that was read.</param>
    public MessageSearchSessionService(
        IChatMessageSocketClient socket,
        LocalizationService localization,
        IWorkspaceSessionState state,
        Func<IReadOnlyList<ChatMessageItem>, bool, CancellationToken, Task<IReadOnlyList<ChatMessageItem>>> named,
        Action<Guid, IReadOnlyList<ChatMessageItem>> noteHistory)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(noteHistory);
        _named = named;
        _noteHistory = noteHistory;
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

        // A result is not followed by later renames, so a name still on its way is given a moment.
        return new MessageSearchPage(OpStatus.Ok, await _named(items, true, ct).ConfigureAwait(false));
    }

    public async Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
        => await this.TakePageAsync(roomId, await _socket
            .GetRoomHistoryAsync(roomId, beforeRoomSeq, limit, ct)
            .ConfigureAwait(false), ct).ConfigureAwait(false);

    public async Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
        => await this.TakePageAsync(roomId, await _socket
            .GetRoomHistoryAroundAsync(roomId, messageId, limit, ct)
            .ConfigureAwait(false), ct).ConfigureAwait(false);

    private async Task<RoomHistoryPage> TakePageAsync(Guid roomId, RoomHistoryOutcome outcome, CancellationToken ct)
    {
        RoomHistoryPage page = this.ToHistoryPage(outcome);
        _noteHistory(roomId, page.Messages);
        return page with { Messages = await _named(page.Messages, false, ct).ConfigureAwait(false) };
    }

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
