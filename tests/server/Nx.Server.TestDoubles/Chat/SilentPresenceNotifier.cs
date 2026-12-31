// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles.Chat;

/// <summary>Presence notifier for tests that do not observe typing or read receipts.</summary>
public sealed class SilentPresenceNotifier : IRoomPresenceNotifier
{
    /// <inheritdoc />
    public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        => Task.CompletedTask;

    /// <inheritdoc />
    public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default)
        => Task.CompletedTask;
}
