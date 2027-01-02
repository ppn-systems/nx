// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Identity.Units.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Socket.Identity.Organizations;

/// <summary>Organization units.</summary>
internal sealed class OrganizationUnitSocketClient : IOrganizationUnitSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public OrganizationUnitSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<(OpStatus Status, OrganizationUnitWire[] Units)> ListOrganizationUnitsAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListOrganizationUnits, ListOrganizationUnitsReply, (OpStatus, OrganizationUnitWire[])>(
            static _ => { },
            static reply => (reply.Status, reply.Units is null
                ? []
                : [.. reply.Units.Select(static src => new OrganizationUnitWire
                {
                    UnitId = src.UnitId,
                    Kind = src.Kind,
                    Name = src.Name,
                    RoomId = src.RoomId,
                    MemberCount = src.MemberCount,
                })]),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid UnitId, Guid RoomId)> UpsertOrganizationUnitAsync(
        Guid unitId,
        OrganizationUnitKind kind,
        string name,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<UpsertOrganizationUnit, UpsertOrganizationUnitReply, (OpStatus, Guid, Guid)>(
            packet =>
            {
                packet.UnitId = unitId;
                packet.Kind = kind;
                packet.Name = name ?? string.Empty;
            },
            static reply => (reply.Status, reply.UnitId, reply.RoomId),
            ct,
            RequestRetryMode.None);

    /// <inheritdoc />
    public Task<OpStatus> DeleteOrganizationUnitAsync(Guid unitId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteOrganizationUnit>(packet => packet.UnitId = unitId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid[] MemberIds)> ListOrganizationUnitMembersAsync(
        Guid unitId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListOrganizationUnitMembers, ListOrganizationUnitMembersReply, (OpStatus, Guid[])>(
            packet => packet.UnitId = unitId,
            static reply => (reply.Status, reply.MemberIds is null ? [] : [.. reply.MemberIds]),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<(OpStatus Status, int Added, int Removed)> ChangeOrganizationUnitMembersAsync(
        Guid unitId,
        Guid[] addMemberIds,
        Guid[] removeMemberIds,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<SetOrganizationUnitMembers, SetOrganizationUnitMembersReply, (OpStatus, int, int)>(
            packet => PopulateSetOrganizationUnitMembers(packet, unitId, addMemberIds, removeMemberIds),
            static reply => (reply.Status, reply.Added, reply.Removed),
            ct,
            RequestRetryMode.None);

    internal static void PopulateSetOrganizationUnitMembers(SetOrganizationUnitMembers packet, Guid unitId, Guid[]? addMemberIds, Guid[]? removeMemberIds)
    {
        packet.UnitId = unitId;
        packet.AddMemberIds = addMemberIds ?? [];
        packet.RemoveMemberIds = removeMemberIds ?? [];
    }
}
