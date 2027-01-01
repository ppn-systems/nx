// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Units;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>Organization unit (class / campus / team) administration over the encrypted session.</summary>
public interface IOrganizationUnitSocketClient
{
    /// <summary>Lists the organization units of the caller's organization.</summary>
    Task<(OpStatus Status, OrganizationUnitWire[] Units)> ListOrganizationUnitsAsync(CancellationToken ct = default);

    /// <summary>Creates (<paramref name="unitId"/> empty) or renames a unit.</summary>
    Task<(OpStatus Status, Guid UnitId, Guid RoomId)> UpsertOrganizationUnitAsync(
        Guid unitId,
        OrganizationUnitKind kind,
        string name,
        CancellationToken ct = default);

    /// <summary>Deletes a unit and archives its managed room.</summary>
    Task<OpStatus> DeleteOrganizationUnitAsync(Guid unitId, CancellationToken ct = default);

    /// <summary>Lists the member identifiers assigned to a unit.</summary>
    Task<(OpStatus Status, Guid[] MemberIds)> ListOrganizationUnitMembersAsync(Guid unitId, CancellationToken ct = default);

    /// <summary>Assigns and unassigns members of a unit; the counts are of what really changed.</summary>
    Task<(OpStatus Status, int Added, int Removed)> ChangeOrganizationUnitMembersAsync(
        Guid unitId,
        Guid[] addMemberIds,
        Guid[] removeMemberIds,
        CancellationToken ct = default);
}
