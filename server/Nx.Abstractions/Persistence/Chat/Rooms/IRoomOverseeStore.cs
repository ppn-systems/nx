// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>
/// Persistence port for audited, read-only oversee reads. Every method writes its audit row in the same
/// transaction as the read and returns data only after that transaction committed.
/// </summary>
public interface IRoomOverseeStore
{
    /// <summary>Lists non-member public/private channels after <paramref name="afterRoomId"/> and audits the read.</summary>
    Task<(bool HasMore, IReadOnlyList<OverseeRoomRecord> Rooms)> ListOverseeRoomsAsync(
        OrganizationId organizationId,
        MemberId overseerId,
        RoomId afterRoomId,
        int limit,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Reads a page of history of a non-member channel and audits the read.</summary>
    Task<OverseeReadOutcome> ReadOverseeHistoryAsync(
        OrganizationId organizationId,
        MemberId overseerId,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        DateTimeOffset now,
        CancellationToken ct = default);
}

/// <summary>Outcome of <see cref="IRoomOverseeStore.ReadOverseeHistoryAsync"/>.</summary>
/// <param name="Status">Operation status; messages are present only for <see cref="OpStatus.Ok"/>.</param>
/// <param name="HasMore">Whether older messages exist before the earliest returned item.</param>
/// <param name="Messages">Messages ordered by ascending room sequence.</param>
public readonly record struct OverseeReadOutcome(OpStatus Status, bool HasMore, IReadOnlyList<MessageRecord> Messages);
