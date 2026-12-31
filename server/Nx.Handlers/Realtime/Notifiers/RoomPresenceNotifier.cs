// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime.Notifiers;

/// <summary>
/// Ephemeral room presence fan-out (typing and read receipts) to the caller-organization room group. Best-effort; payloads carry ids only.
/// </summary>
internal sealed class RoomPresenceNotifier : IRoomPresenceNotifier
{
    private readonly IConnectionHub _hub;
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly RealtimeFailureLog _failures;

    public RoomPresenceNotifier(
        IConnectionHub hub,
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        RealtimeFailureLog? failures = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        _hub = hub;
        _broadcaster = broadcaster;
        _groups = groups;
        _failures = failures ?? RealtimeFailureLog.Disabled;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Typing is an ephemeral best-effort signal.")]
    public async Task PublishTypingAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        bool isTyping,
        ulong? excludeConnectionKey = null,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<RoomTypingEvent> lease = PacketFactory<RoomTypingEvent>.Acquire();
            RoomTypingEvent packet = lease.Value;
            packet.RoomId = roomId.Value;
            packet.MemberId = memberId.Value;
            packet.IsTyping = isTyping;

            string group = RealtimeGroupNames.Room(organizationId, roomId);
            IConnection? excluded = excludeConnectionKey is { } key ? _hub.GetConnection(key) : null;
            if (excluded is not null && !excluded.IsDisposed)
            {
                await _broadcaster.MulticastExceptAsync(_groups, group, excluded, packet, true, ct).ConfigureAwait(false);
            }
            else
            {
                await _broadcaster.MulticastAsync(_groups, group, packet, true, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.RoomTyping, organizationId, ex);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Receipts are best-effort; clients converge via GetRoomReadStates.")]
    public async Task PublishReadReceiptAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long lastReadSeq,
        CancellationToken ct = default)
    {
        try
        {
            using PacketScope<RoomReadReceiptEvent> lease = PacketFactory<RoomReadReceiptEvent>.Acquire();
            RoomReadReceiptEvent packet = lease.Value;
            packet.RoomId = roomId.Value;
            packet.MemberId = memberId.Value;
            packet.LastReadSeq = lastReadSeq;

            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Room(organizationId, roomId), packet, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.RoomReadReceipt, organizationId, ex);
        }
    }
}
