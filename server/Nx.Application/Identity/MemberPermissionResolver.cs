// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Resolves, refreshes, and pushes runtime effective RBAC permission sets for organization members.
/// </summary>
public sealed class MemberPermissionResolver : IMemberPermissionResolver
{
    private readonly IOrganizationRoleStore _roleStore;
    private readonly IMemberRoleBatchStore _batchStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly ISessionRealtimeControl _realtimeControl;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="MemberPermissionResolver"/>.</summary>
    public MemberPermissionResolver(
        IOrganizationRoleStore roleStore,
        IMemberRoleBatchStore batchStore,
        IMemberDirectoryReader memberDirectory,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(roleStore);
        ArgumentNullException.ThrowIfNull(batchStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _roleStore = roleStore;
        _batchStore = batchStore;
        _memberDirectory = memberDirectory;
        _realtimeControl = realtimeControl;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<EffectivePermissionSet> ResolveEffectivePermissionsAsync(
        MemberRecord member,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);

        MemberPermissionInputs inputs = await _roleStore
            .LoadMemberPermissionInputsAsync(member.OrganizationId, member.Id, ct)
            .ConfigureAwait(false);

        return ComposeEffectivePermissions(member, inputs, _timeProvider.GetUtcNow());
    }

    /// <summary>
    /// Pure, synchronous composition of <paramref name="member"/>'s effective permissions from already-read
    /// <paramref name="inputs"/>: compiled assigned roles when there is at least one assignment, otherwise the member's
    /// stored role summary fallback. Shared by <see cref="ResolveEffectivePermissionsAsync"/> and session resume.
    /// </summary>
    public static EffectivePermissionSet ComposeEffectivePermissions(
        MemberRecord member,
        MemberPermissionInputs inputs,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(inputs);

        return inputs.Assignments.Count > 0
            ? EffectivePermissionSet.FromAssignedRoles(inputs.Assignments, inputs.Catalog, nowUtc)
            : SystemRoleCatalog.CompileFallback(member.OrganizationId, member.Role, member.Capabilities);
    }

    /// <inheritdoc />
    public async Task<EffectivePermissionSet> RefreshMemberPermissionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool forceEmptyWhenNoAssignments,
        CancellationToken ct = default)
    {
        IReadOnlyList<MemberAssignedRole> assignments = await _roleStore
            .ListMemberRoleAssignmentsAsync(organizationId, memberId, ct)
            .ConfigureAwait(false);

        EffectivePermissionSet next;
        if (assignments.Count > 0)
        {
            IReadOnlyList<OrganizationRoleDefinition> catalog = await _roleStore
                .ListOrganizationRolesAsync(organizationId, ct)
                .ConfigureAwait(false);
            next = EffectivePermissionSet.FromAssignedRoles(assignments, catalog, _timeProvider.GetUtcNow());
        }
        else if (forceEmptyWhenNoAssignments)
        {
            next = EffectivePermissionSet.Empty;
        }
        else
        {
            MemberRecord? member = await _memberDirectory
                .GetMemberAsync(organizationId, memberId, ct)
                .ConfigureAwait(false);
            next = member is not null
                ? SystemRoleCatalog.CompileFallback(organizationId, member.Role, member.Capabilities)
                : EffectivePermissionSet.Empty;
        }

        int newEpoch = await _roleStore
            .UpdateMemberRoleSummaryAndBumpEpochAsync(
                organizationId,
                memberId,
                next.ToSummaryRole(),
                next.ToSummaryCapabilities(),
                ct)
            .ConfigureAwait(false);

        await _realtimeControl
            .NotifyMemberPermissionsChangedAsync(organizationId, memberId, next, newEpoch, ct)
            .ConfigureAwait(false);

        return next;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EffectivePermissionSet>> RefreshMembersPermissionsAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        if (memberIds.Count == 0)
        {
            return [];
        }

        IReadOnlyList<(MemberId MemberId, MemberAssignedRole Assignment)> rows = await _batchStore
            .ListMemberRoleAssignmentsForMembersAsync(organizationId, memberIds, ct)
            .ConfigureAwait(false);

        Dictionary<MemberId, List<MemberAssignedRole>> byMember = [];
        for (int i = 0; i < rows.Count; i++)
        {
            if (!byMember.TryGetValue(rows[i].MemberId, out List<MemberAssignedRole>? list))
            {
                list = [];
                byMember[rows[i].MemberId] = list;
            }

            list.Add(rows[i].Assignment);
        }

        Dictionary<string, CompiledRole>? compiledCatalog = null;
        if (byMember.Count > 0)
        {
            IReadOnlyList<OrganizationRoleDefinition> catalog = await _roleStore
                .ListOrganizationRolesAsync(organizationId, ct)
                .ConfigureAwait(false);
            compiledCatalog = RoleHierarchyCompiler.CompileCatalog(catalog);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        EffectivePermissionSet[] sets = new EffectivePermissionSet[memberIds.Count];
        MemberRoleSummaryUpdate[] updates = new MemberRoleSummaryUpdate[memberIds.Count];
        for (int i = 0; i < memberIds.Count; i++)
        {
            EffectivePermissionSet next = compiledCatalog is not null && byMember.TryGetValue(memberIds[i], out List<MemberAssignedRole>? assignments)
                ? EffectivePermissionSet.FromAssignedRoles(assignments, compiledCatalog, now)
                : EffectivePermissionSet.Empty;
            sets[i] = next;
            updates[i] = new MemberRoleSummaryUpdate(memberIds[i], next.ToSummaryRole(), next.ToSummaryCapabilities());
        }

        IReadOnlyList<(MemberId MemberId, int PermissionEpoch)> epochs = await _batchStore
            .UpdateMemberRoleSummariesAndBumpEpochAsync(organizationId, updates, ct)
            .ConfigureAwait(false);

        Dictionary<MemberId, int> epochByMember = new(epochs.Count);
        for (int i = 0; i < epochs.Count; i++)
        {
            epochByMember[epochs[i].MemberId] = epochs[i].PermissionEpoch;
        }

        for (int i = 0; i < memberIds.Count; i++)
        {
            int epoch = epochByMember.TryGetValue(memberIds[i], out int bumped) ? bumped : 1;
            await _realtimeControl
                .NotifyMemberPermissionsChangedAsync(organizationId, memberIds[i], sets[i], epoch, ct)
                .ConfigureAwait(false);
        }

        return sets;
    }

    /// <inheritdoc />
    public ValueTask<EffectivePermissionSet?> RefreshPermissionsIfExpiredAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet currentPermissions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(currentPermissions);

        if (!currentPermissions.HasExpiredAssignmentAt(_timeProvider.GetUtcNow()))
        {
            return ValueTask.FromResult<EffectivePermissionSet?>(null);
        }

        return this.RefreshExpiredPermissionsCoreAsync(organizationId, memberId, ct);
    }

    private async ValueTask<EffectivePermissionSet?> RefreshExpiredPermissionsCoreAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
        => await this
            .RefreshMemberPermissionsAsync(organizationId, memberId, forceEmptyWhenNoAssignments: true, ct)
            .ConfigureAwait(false);
}
