// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;

namespace Nx.Abstractions.Persistence.OrganizationUnits;

/// <summary>
/// Result of one organization-unit mutation transaction: the status plus the post-commit delta the service needs for realtime fan-out.
/// </summary>
/// <param name="Status">Outcome; every non-<see cref="OpStatus.Ok"/> status means nothing was written.</param>
/// <param name="UnitId">Affected unit identifier.</param>
/// <param name="RoomId">Managed room identifier.</param>
/// <param name="Added">Assignments added (set-members only).</param>
/// <param name="Removed">Assignments removed (set-members only).</param>
/// <param name="RoomAddedMemberIds">Members whose <c>room_member</c> row was inserted by the reconcile.</param>
/// <param name="RoomRemovedMemberIds">Members whose <c>room_member</c> row was deleted by the reconcile (assigned or stray).</param>
/// <param name="AffectedMemberIds">Room members to notify for rename (current) and delete (captured before archive).</param>
/// <param name="MetadataVersion">Room metadata version after the change (rename and delete).</param>
public sealed record OrganizationUnitMutationOutcome(
    OpStatus Status,
    Guid UnitId,
    RoomId RoomId,
    int Added,
    int Removed,
    IReadOnlyList<MemberId> RoomAddedMemberIds,
    IReadOnlyList<MemberId> RoomRemovedMemberIds,
    IReadOnlyList<MemberId> AffectedMemberIds,
    int MetadataVersion)
{
    /// <summary>Pending invitations to the managed room that the reconcile settled (members added) or cancelled (members removed).</summary>
    public IReadOnlyList<ClosedRoomInvitation> ClosedInvitations { get; init; } = [];

    /// <summary>Creates an outcome that carries only a non-success <paramref name="status"/>.</summary>
    public static OrganizationUnitMutationOutcome Failed(OpStatus status)
        => new(status, Guid.Empty, RoomId.Empty, 0, 0, [], [], [], 0);
}

/// <summary>
/// Persistence port for organization units. Every mutating method is one transaction that also writes its audit row,
/// keeps <c>organization_unit_member</c> and the managed room's <c>room_member</c> rows identical, and commits once.
/// </summary>
public interface IOrganizationUnitStore
{
    /// <summary>Lists every unit of the organization with its member count, ordered by kind then name.</summary>
    Task<IReadOnlyList<OrganizationUnitRecord>> ListUnitsAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Lists the member ids assigned to a unit; <see cref="OpStatus.NotFound"/> when the unit is absent.</summary>
    Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(
        OrganizationId organizationId,
        Guid unitId,
        CancellationToken ct = default);

    /// <summary>Creates a unit with its managed private-channel room; <see cref="OpStatus.Conflict"/> on a duplicate (kind, name).</summary>
    Task<OrganizationUnitMutationOutcome> CreateUnitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        OrganizationUnitKind kind,
        string name,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Renames a unit and its managed room.</summary>
    Task<OrganizationUnitMutationOutcome> RenameUnitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        Guid unitId,
        string name,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Assigns and unassigns the given members and reconciles the managed room's membership in the same transaction, under the
    /// unit's row lock. Returns <see cref="OpStatus.Invalid"/>, changing nothing, when an added member cannot be assigned or the
    /// unit would hold more than <c>OrganizationUnitRules.MaxAssignedMembers</c> afterwards.
    /// </summary>
    Task<OrganizationUnitMutationOutcome> ChangeUnitMembersAsync(
        OrganizationId organizationId,
        MemberId actorId,
        Guid unitId,
        IReadOnlyList<MemberId> addMemberIds,
        IReadOnlyList<MemberId> removeMemberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Deletes a unit and its assignments and archives (never deletes) its managed room.</summary>
    Task<OrganizationUnitMutationOutcome> DeleteUnitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        Guid unitId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
