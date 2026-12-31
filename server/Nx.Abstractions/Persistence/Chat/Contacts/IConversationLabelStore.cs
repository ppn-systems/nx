// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Contacts;

/// <summary>
/// Segregated persistence port for per-member personal conversation labels and room assignments.
/// </summary>
public interface IConversationLabelStore
{
    /// <summary>Lists all personal conversation labels owned by <paramref name="memberId"/> in <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<ConversationLabelRecord>> ListMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>Creates or updates a personal conversation label and replaces its assigned room IDs.</summary>
    Task<(OpStatus Status, ConversationLabelRecord? Label)> UpsertMemberLabelAsync(
        ConversationLabelRecord label,
        bool isCreate,
        CancellationToken ct = default);

    /// <summary>Deletes a personal conversation label owned by <paramref name="memberId"/>.</summary>
    Task<OpStatus> DeleteMemberLabelAsync(
        OrganizationId organizationId,
        MemberId memberId,
        LabelId labelId,
        CancellationToken ct = default);

    /// <summary>Replaces the personal labels assigned to <paramref name="roomId"/> for <paramref name="memberId"/>.</summary>
    Task<OpStatus> SetRoomMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        IReadOnlyList<LabelId> labelIds,
        CancellationToken ct = default);
}
