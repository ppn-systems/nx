// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Rooms.Abstractions;

/// <summary>
/// Conversation labels: the member's own, and the organization's tags on customer conversations. The summaries below
/// speak of the member's own; the tags answer the same calls for the organization.
/// </summary>
public interface IConversationLabelWorkspaceSession
{
    /// <summary>Raised when the member's conversation labels are updated from another device.</summary>
    event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged;

    /// <summary>Loads all personal conversation labels for the signed-in member.</summary>
    Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default);

    /// <summary>Creates or updates a personal conversation label and its assigned room IDs.</summary>
    Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default);

    /// <summary>Deletes a personal conversation label owned by the signed-in member.</summary>
    Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default);

    /// <summary>Replaces the personal labels assigned to <paramref name="roomId"/>.</summary>
    Task<OpStatus> SetRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default);
}
