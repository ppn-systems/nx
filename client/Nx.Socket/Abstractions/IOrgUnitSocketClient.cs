// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;

namespace Nx.Socket.Abstractions;

/// <summary>Organization unit (class / campus / team) administration over the encrypted session.</summary>
public interface IOrgUnitSocketClient
{
    /// <summary>Lists the organization units of the caller's organization.</summary>
    Task<(OpStatus Status, OrgUnitWire[] Units)> ListOrgUnitsAsync(CancellationToken ct = default);

    /// <summary>Creates (<paramref name="unitId"/> empty) or renames a unit.</summary>
    Task<(OpStatus Status, Guid UnitId, Guid RoomId)> UpsertOrgUnitAsync(
        Guid unitId,
        OrgUnitKind kind,
        string name,
        CancellationToken ct = default);

    /// <summary>Deletes a unit and archives its managed room.</summary>
    Task<OpStatus> DeleteOrgUnitAsync(Guid unitId, CancellationToken ct = default);

    /// <summary>Lists the member identifiers assigned to a unit.</summary>
    Task<(OpStatus Status, Guid[] MemberIds)> ListOrgUnitMembersAsync(Guid unitId, CancellationToken ct = default);

    /// <summary>Replaces the full assigned member set of a unit.</summary>
    Task<(OpStatus Status, int Added, int Removed)> SetOrgUnitMembersAsync(
        Guid unitId,
        Guid[] memberIds,
        CancellationToken ct = default);
}
