// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;

namespace Nx.Abstractions.Identity.Organizations;

/// <summary>
/// Organization-unit administration (class, campus, team). Every operation requires <c>organization.unit.manage</c>.
/// </summary>
public interface IOrganizationUnitService
{
    /// <summary>Lists the organization's units.</summary>
    Task<(OpStatus Status, IReadOnlyList<OrganizationUnitRecord> Units)> ListUnitsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Creates a unit (empty <paramref name="unitId"/>) or renames an existing one (kind is ignored on update).</summary>
    Task<(OpStatus Status, Guid UnitId, RoomId RoomId)> UpsertUnitAsync(
        RequestContext context,
        Guid unitId,
        OrganizationUnitKind kind,
        string? name,
        CancellationToken ct = default);

    /// <summary>Deletes a unit and archives its managed room.</summary>
    Task<OpStatus> DeleteUnitAsync(RequestContext context, Guid unitId, CancellationToken ct = default);

    /// <summary>Lists the member ids assigned to a unit.</summary>
    Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(
        RequestContext context,
        Guid unitId,
        CancellationToken ct = default);

    /// <summary>
    /// Assigns <paramref name="addMemberIds"/> and unassigns <paramref name="removeMemberIds"/> (idempotent); the counts are
    /// of what really changed. An id in both lists is <see cref="OpStatus.Invalid"/>.
    /// </summary>
    Task<(OpStatus Status, int Added, int Removed)> ChangeUnitMembersAsync(
        RequestContext context,
        Guid unitId,
        IReadOnlyList<MemberId> addMemberIds,
        IReadOnlyList<MemberId> removeMemberIds,
        CancellationToken ct = default);
}
