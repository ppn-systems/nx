// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Contacts;

/// <summary>
/// Segregated application service managing per-member personal conversation labels.
/// </summary>
public interface IConversationLabelService
{
    /// <summary>Synchronizes all personal conversation labels owned by the authenticated member.</summary>
    Task<SyncConversationLabelsResult> SyncLabelsAsync(
        RequestContext context,
        CancellationToken ct = default);

    /// <summary>Creates or updates a personal conversation label owned by the authenticated member.</summary>
    Task<UpsertConversationLabelResult> UpsertLabelAsync(
        RequestContext context,
        UpsertConversationLabelCommand command,
        CancellationToken ct = default);

    /// <summary>Deletes a personal conversation label owned by the authenticated member.</summary>
    Task<OpStatus> DeleteLabelAsync(
        RequestContext context,
        LabelId labelId,
        CancellationToken ct = default);

    /// <summary>Replaces the personal labels assigned to <paramref name="roomId"/> for the authenticated member.</summary>
    Task<OpStatus> SetRoomLabelsAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<LabelId> labelIds,
        CancellationToken ct = default);
}
