// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Labels;

namespace Nx.Socket.Chat.Abstractions;

/// <summary>
/// Personal conversation label management and realtime synchronization.
/// </summary>
public interface IConversationLabelSocketClient
{
    /// <summary>Synchronizes the caller's personal conversation labels.</summary>
    Task<SyncConversationLabelsOutcome> SyncConversationLabelsAsync(CancellationToken ct = default);

    /// <summary>Creates or updates a personal conversation label and its assigned room IDs.</summary>
    Task<UpsertConversationLabelOutcome> UpsertConversationLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        Guid[]? roomIds = null,
        CancellationToken ct = default);

    /// <summary>Deletes a personal conversation label owned by the caller.</summary>
    Task<OpStatus> DeleteConversationLabelAsync(Guid labelId, CancellationToken ct = default);

    /// <summary>Replaces the personal labels assigned to a room.</summary>
    Task<OpStatus> SetRoomConversationLabelsAsync(
        Guid roomId,
        Guid[]? labelIds = null,
        CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited multi-device conversation label synchronization pushes.</summary>
    IDisposable SubscribeConversationLabelsChanged(Action<IReadOnlyList<ConversationLabelSnapshot>> callback);
}
