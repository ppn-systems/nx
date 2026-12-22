// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

/// <summary>What a connection is told before it is closed because its session was revoked.</summary>
internal static class SessionRevokedNotice
{
    public const string CloseReason = "session revoked";

    public static async Task SendAsync(IConnection connection, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct)
    {
        using PacketScope<SessionRevokedEvent> lease = PacketFactory<SessionRevokedEvent>.Acquire();
        lease.Value.DeviceSessionId = sessionId.Value;
        lease.Value.Reason = reason;
        await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
    }
}
