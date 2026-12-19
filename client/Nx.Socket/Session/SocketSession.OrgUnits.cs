// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public async Task<(OpStatus Status, OrgUnitWire[] Units)> ListOrgUnitsAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListOrgUnits> lease = PacketFactory<ListOrgUnits>.Acquire();
        using ListOrgUnitsReply reply = await this
            .RequestAsync<ListOrgUnitsReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        OrgUnitWire[] cloned = reply.Units is null || reply.Units.Length == 0
            ? []
            : new OrgUnitWire[reply.Units.Length];

        for (int i = 0; i < cloned.Length; i++)
        {
            OrgUnitWire src = reply.Units![i];
            cloned[i] = new OrgUnitWire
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
    public async Task<(OpStatus Status, Guid UnitId, Guid RoomId)> UpsertOrgUnitAsync(
        Guid unitId,
        OrgUnitKind kind,
        string name,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<UpsertOrgUnit> lease = PacketFactory<UpsertOrgUnit>.Acquire();
        lease.Value.UnitId = unitId;
        lease.Value.Kind = kind;
        lease.Value.Name = name ?? string.Empty;

        using UpsertOrgUnitReply reply = await this
            .RequestAsync<UpsertOrgUnitReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.UnitId, reply.RoomId);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteOrgUnitAsync(Guid unitId, CancellationToken ct = default)
        => this.SendMutationAsync<DeleteOrgUnit>(packet => packet.UnitId = unitId, ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid[] MemberIds)> ListOrgUnitMembersAsync(
        Guid unitId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListOrgUnitMembers> lease = PacketFactory<ListOrgUnitMembers>.Acquire();
        lease.Value.UnitId = unitId;

        using ListOrgUnitMembersReply reply = await this
            .RequestAsync<ListOrgUnitMembersReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.MemberIds is null ? [] : [.. reply.MemberIds]);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, int Added, int Removed)> SetOrgUnitMembersAsync(
        Guid unitId,
        Guid[] memberIds,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SetOrgUnitMembers> lease = PacketFactory<SetOrgUnitMembers>.Acquire();
        lease.Value.UnitId = unitId;
        lease.Value.MemberIds = memberIds ?? [];

        using SetOrgUnitMembersReply reply = await this
            .RequestAsync<SetOrgUnitMembersReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Added, reply.Removed);
    }
}
