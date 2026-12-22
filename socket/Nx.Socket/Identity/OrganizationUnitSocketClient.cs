// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Identity.Units.S2C;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;

namespace Nx.Socket.Identity;

/// <summary>Organization units.</summary>
internal sealed class OrganizationUnitSocketClient : IOrganizationUnitSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public OrganizationUnitSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public async Task<(OpStatus Status, OrganizationUnitWire[] Units)> ListOrganizationUnitsAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ListOrganizationUnits> lease = PacketFactory<ListOrganizationUnits>.Acquire();
        using ListOrganizationUnitsReply reply = await _channel
            .RequestAsync<ListOrganizationUnitsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        OrganizationUnitWire[] cloned = reply.Units is null || reply.Units.Length == 0
            ? []
            : new OrganizationUnitWire[reply.Units.Length];

        for (int i = 0; i < cloned.Length; i++)
        {
            OrganizationUnitWire src = reply.Units![i];
            cloned[i] = new OrganizationUnitWire
            {
                UnitId = src.UnitId,
                Kind = src.Kind,
                Name = src.Name,
                RoomId = src.RoomId,
                MemberCount = src.MemberCount,
            };
        }

        return (reply.Status, cloned);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid UnitId, Guid RoomId)> UpsertOrganizationUnitAsync(
        Guid unitId,
        OrganizationUnitKind kind,
        string name,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<UpsertOrganizationUnit> lease = PacketFactory<UpsertOrganizationUnit>.Acquire();
        lease.Value.UnitId = unitId;
        lease.Value.Kind = kind;
        lease.Value.Name = name ?? string.Empty;

        using UpsertOrganizationUnitReply reply = await _channel
            .RequestAsync<UpsertOrganizationUnitReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.UnitId, reply.RoomId);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteOrganizationUnitAsync(Guid unitId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteOrganizationUnit>(packet => packet.UnitId = unitId, ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid[] MemberIds)> ListOrganizationUnitMembersAsync(
        Guid unitId,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ListOrganizationUnitMembers> lease = PacketFactory<ListOrganizationUnitMembers>.Acquire();
        lease.Value.UnitId = unitId;

        using ListOrganizationUnitMembersReply reply = await _channel
            .RequestAsync<ListOrganizationUnitMembersReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.MemberIds is null ? [] : [.. reply.MemberIds]);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, int Added, int Removed)> SetOrganizationUnitMembersAsync(
        Guid unitId,
        Guid[] memberIds,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<SetOrganizationUnitMembers> lease = PacketFactory<SetOrganizationUnitMembers>.Acquire();
        lease.Value.UnitId = unitId;
        lease.Value.MemberIds = memberIds ?? [];

        using SetOrganizationUnitMembersReply reply = await _channel
            .RequestAsync<SetOrganizationUnitMembersReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Added, reply.Removed);
    }
}
