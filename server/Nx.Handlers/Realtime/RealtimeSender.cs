// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Domain.Identifiers;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

/// <summary>
/// The two best-effort sends the realtime notifiers share: one packet to the organization's omnichannel readers, or one
/// packet to each connection of a member. A failure is reported under the caller's operation and never thrown.
/// </summary>
internal sealed class RealtimeSender
{
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly RealtimeFailureLog _failures;

    public RealtimeSender(IConnectionBroadcaster broadcaster, IConnectionGroupRegistry groups, ConnectionRegistry registry, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(failures);
        _broadcaster = broadcaster;
        _groups = groups;
        _registry = registry;
        _failures = failures;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge by reading the state again.")]
    internal async Task ToReadersAsync<TPacket, TState>(
        RealtimeOperation operation,
        OrganizationId organizationId,
        Func<PacketScope<TPacket>> rent,
        TState state,
        Action<TPacket, TState> fill,
        CancellationToken ct)
        where TPacket : PacketBase<TPacket>, IPacketStaticOpcode, new()
    {
        try
        {
            using PacketScope<TPacket> lease = rent();
            fill(lease.Value, state);
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(operation, organizationId, ex);
        }
    }

    /// <summary>Each connection except <paramref name="excluded"/> gets its own packet, and one that fails does not stop the others.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push; a client that misses it reads the state again.")]
    internal async Task ToMemberAsync<TPacket, TState>(
        RealtimeOperation operation,
        OrganizationId organizationId,
        MemberId memberId,
        Func<PacketScope<TPacket>> rent,
        TState state,
        Action<TPacket, TState> fill,
        IConnection? excluded,
        CancellationToken ct)
        where TPacket : PacketBase<TPacket>, IPacketStaticOpcode, new()
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, memberId);
        for (int i = 0; i < connections.Count; i++)
        {
            IConnection connection = connections[i];
            if (connection.IsDisposed || ReferenceEquals(connection, excluded))
            {
                continue;
            }

            try
            {
                using PacketScope<TPacket> lease = rent();
                fill(lease.Value, state);
                await connection.SendAsync(lease.Value, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failures.Report(operation, organizationId, ex);
            }
        }
    }
}
