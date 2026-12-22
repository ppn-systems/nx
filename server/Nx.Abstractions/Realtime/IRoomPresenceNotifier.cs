// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Segregated realtime port for ephemeral room presence signals: typing and read receipts.
/// Pushes never carry message text.
/// </summary>
public interface IRoomPresenceNotifier
{
    /// <summary>Pushes a typing signal to the room group of <paramref name="organizationId"/>, excluding the sender's connection.</summary>
    Task PublishTypingAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        bool isTyping,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default);

    /// <summary>Pushes an advanced read position to the room group of <paramref name="organizationId"/>.</summary>
    Task PublishReadReceiptAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long lastReadSeq,
        CancellationToken ct = default);
}
