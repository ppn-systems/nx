// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Identity.Units.S2C;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public async Task<(OpStatus Status, OrganizationUnitWire[] Units)> ListOrganizationUnitsAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListOrganizationUnits> lease = PacketFactory<ListOrganizationUnits>.Acquire();
        using ListOrganizationUnitsReply reply = await this
            .RequestAsync<ListOrganizationUnitsReply>(lease.Value, DefaultRequestTimeoutMs, ct)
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
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<UpsertOrganizationUnit> lease = PacketFactory<UpsertOrganizationUnit>.Acquire();
        lease.Value.UnitId = unitId;
        lease.Value.Kind = kind;
        lease.Value.Name = name ?? string.Empty;

        using UpsertOrganizationUnitReply reply = await this
            .RequestAsync<UpsertOrganizationUnitReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.UnitId, reply.RoomId);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteOrganizationUnitAsync(Guid unitId, CancellationToken ct = default)
        => this.SendMutationAsync<DeleteOrganizationUnit>(packet => packet.UnitId = unitId, ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid[] MemberIds)> ListOrganizationUnitMembersAsync(
        Guid unitId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListOrganizationUnitMembers> lease = PacketFactory<ListOrganizationUnitMembers>.Acquire();
        lease.Value.UnitId = unitId;

        using ListOrganizationUnitMembersReply reply = await this
            .RequestAsync<ListOrganizationUnitMembersReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.MemberIds is null ? [] : [.. reply.MemberIds]);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, int Added, int Removed)> SetOrganizationUnitMembersAsync(
        Guid unitId,
        Guid[] memberIds,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SetOrganizationUnitMembers> lease = PacketFactory<SetOrganizationUnitMembers>.Acquire();
        lease.Value.UnitId = unitId;
        lease.Value.MemberIds = memberIds ?? [];

        using SetOrganizationUnitMembersReply reply = await this
            .RequestAsync<SetOrganizationUnitMembersReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Added, reply.Removed);
    }
}
