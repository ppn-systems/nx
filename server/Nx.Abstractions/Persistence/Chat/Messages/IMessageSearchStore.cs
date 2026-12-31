// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Keyset cursor for search paging: only rows strictly older than <c>(CreatedAtUtc, MessageId)</c> are returned.
/// </summary>
/// <param name="CreatedAtUtc">Creation time of the last row of the previous page (millisecond precision).</param>
/// <param name="MessageId">Identifier of the last row of the previous page.</param>
public readonly record struct SearchCursor(DateTimeOffset CreatedAtUtc, MessageId MessageId);

/// <summary>
/// Segregated persistence port for searching room messages.
/// </summary>
public interface IMessageSearchStore
{
    /// <summary>Searches non-recalled, non-expired messages inside <paramref name="roomId"/> visible to <paramref name="memberId"/>.</summary>
    Task<IReadOnlyList<MessageRecord>> SearchRoomMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default);

    /// <summary>
    /// Searches message bodies across every room <paramref name="memberId"/> belongs to (membership comes from the SQL join).
    /// The unindexed attachment file-name match is room-scoped only and is not applied here.
    /// </summary>
    Task<IReadOnlyList<MessageRecord>> SearchMessagesAllRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default);
}
