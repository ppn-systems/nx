// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Labels;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Labels.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Socket.Chat.Labels;

/// <summary>Personal conversation labels.</summary>
internal sealed class ConversationLabelSocketClient : IConversationLabelSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ConversationLabelSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Synchronizes the caller's personal conversation labels.</summary>
    public Task<SyncConversationLabelsOutcome> SyncConversationLabelsAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<SyncConversationLabels, SyncConversationLabelsReply, SyncConversationLabelsOutcome>(
            static _ => { },
            static reply => new SyncConversationLabelsOutcome(reply.Status, CopyLabels(reply.Labels)),
            ct,
            RequestRetryMode.Idempotent);

    /// <summary>Creates or updates a personal conversation label and its assigned room IDs.</summary>
    public Task<UpsertConversationLabelOutcome> UpsertConversationLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        Guid[]? roomIds = null,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<UpsertConversationLabel, UpsertConversationLabelReply, UpsertConversationLabelOutcome>(
            packet =>
            {
                packet.LabelId = labelId;
                packet.Name = name ?? string.Empty;
                packet.ColorIndex = colorIndex;
                packet.SortOrder = sortOrder;
                packet.RoomIds = roomIds ?? [];
            },
            static reply => new UpsertConversationLabelOutcome(reply.Status, reply.Status == OpStatus.Ok ? CopyLabel(reply.Label) : null),
            ct,
            RequestRetryMode.None);

    /// <summary>Deletes a personal conversation label owned by the caller.</summary>
    public Task<OpStatus> DeleteConversationLabelAsync(Guid labelId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteConversationLabel>(
            p => p.LabelId = labelId,
            ct);

    /// <summary>Replaces the personal labels assigned to a room.</summary>
    public Task<OpStatus> SetRoomConversationLabelsAsync(
        Guid roomId,
        Guid[]? labelIds = null,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<SetRoomConversationLabels>(
            p =>
            {
                p.RoomId = roomId;
                p.LabelIds = labelIds ?? [];
            },
            ct);

    /// <summary>Subscribes to unsolicited multi-device conversation label synchronization pushes.</summary>
    public IDisposable SubscribeConversationLabelsChanged(Action<IReadOnlyList<ConversationLabelSnapshot>> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return _channel.Subscribe<ConversationLabelsChangedEvent>(pkt => callback(CopyLabels(pkt.Labels)));
    }

    private static ConversationLabelSnapshot[] CopyLabels(ConversationLabelWire[]? labels)
        => labels is null ? [] : [.. labels.Select(CopyLabel)];

    private static ConversationLabelSnapshot CopyLabel(ConversationLabelWire wire)
    {
        Guid[] roomIds = wire.RoomIds is null ? [] : [.. wire.RoomIds];

        return new ConversationLabelSnapshot(
            wire.LabelId,
            wire.Name ?? string.Empty,
            wire.ColorIndex,
            wire.SortOrder,
            roomIds);
    }
}
