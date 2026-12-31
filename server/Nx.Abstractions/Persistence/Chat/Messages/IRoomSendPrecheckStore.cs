// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>Organization-isolated read port that batches the advisory pre-send checks into one transaction.</summary>
public interface IRoomSendPrecheckStore
{
    /// <summary>
    /// Reads the room, the caller's membership, member statuses and the direct-message policy in one transaction without taking a lock.
    /// </summary>
    /// <param name="organizationId">The organization every statement is scoped by.</param>
    /// <param name="roomId">The target room.</param>
    /// <param name="callerId">The sending member.</param>
    /// <param name="mentionCandidates">Mention candidates; may contain duplicates (deduplicated by the store) and never an empty id.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<RoomSendPrecheck> GetSendPrecheckAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId callerId,
        IReadOnlyList<MemberId> mentionCandidates,
        CancellationToken ct = default);
}
