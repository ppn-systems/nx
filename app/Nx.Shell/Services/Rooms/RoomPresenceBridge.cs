// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.Shell.Services.Rooms;

/// <summary><see cref="IRoomPresenceSource"/> over the chat socket; drops the caller's own activity.</summary>
internal sealed class RoomPresenceBridge : IRoomPresenceSource
{
    private readonly IChatMessageSocketClient _socket;
    private readonly Guid _selfMemberId;
    private readonly Func<Guid, bool>? _isChannelRoom;
    private readonly IChannelToolsWorkspaceSession? _channelTools;
    private readonly IDisposable _typingSub;
    private readonly IDisposable _receiptSub;

    public RoomPresenceBridge(
        IChatMessageSocketClient socket,
        Guid selfMemberId,
        Func<Guid, bool>? isChannelRoom = null,
        IChannelToolsWorkspaceSession? channelTools = null)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _socket = socket;
        _selfMemberId = selfMemberId;
        _isChannelRoom = isChannelRoom;
        _channelTools = channelTools;
        _typingSub = socket.SubscribeRoomTyping(this.OnTyping);
        _receiptSub = socket.SubscribeRoomReadReceipts(this.OnReceipt);
    }

    public event Action<Guid, Guid, bool>? TypingChanged;

    public event Action<Guid, Guid, long>? ReadReceived;

    public async Task<RoomReadReceiptSummary> LoadReadStatesAsync(Guid roomId, CancellationToken ct)
    {
        RoomReadStatesOutcome outcome = await _socket.GetRoomReadStatesAsync(roomId, ct).ConfigureAwait(false);
        if (outcome.Status != OpStatus.Ok || !outcome.ReceiptsEnabled)
        {
            return RoomReadReceiptSummary.Disabled;
        }

        if (outcome.IsAggregate)
        {
            return new RoomReadReceiptSummary(true, true, new Dictionary<Guid, long>(), outcome.ReadSeqs);
        }

        Dictionary<Guid, long> positions = new(outcome.MemberIds.Count);
        for (int i = 0; i < outcome.MemberIds.Count && i < outcome.ReadSeqs.Count; i++)
        {
            positions[outcome.MemberIds[i]] = outcome.ReadSeqs[i];
        }

        return new RoomReadReceiptSummary(true, false, positions, []);
    }

    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
        => _isChannelRoom is not null && _channelTools is not null && _isChannelRoom(roomId)
            ? _channelTools.SendTypingAsync(roomId, isTyping, ct)
            : _socket.SetTypingAsync(roomId, isTyping, ct);

    public void Dispose()
    {
        _typingSub.Dispose();
        _receiptSub.Dispose();
    }

    private void OnTyping(RoomTypingPush push)
    {
        if (push.MemberId != _selfMemberId)
        {
            this.TypingChanged?.Invoke(push.RoomId, push.MemberId, push.IsTyping);
        }
    }

    private void OnReceipt(RoomReadReceiptPush push)
    {
        if (push.MemberId != _selfMemberId)
        {
            this.ReadReceived?.Invoke(push.RoomId, push.MemberId, push.LastReadSeq);
        }
    }
}
