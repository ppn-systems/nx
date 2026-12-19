// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Manages organization system/custom RBAC roles, inheritance DAG validation, permission-subset
/// anti-escalation, time-boxed assignments, and live permission fan-out.
/// </summary>
public sealed class OrganizationRbacService : IOrganizationRbacService
{
    private readonly IOrganizationRoleStore _roleStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly ISessionRealtimeControl _realtimeControl;
    private readonly IMemberPermissionResolver _resolver;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="OrganizationRbacService"/> with segregated persistence and realtime ports.</summary>
    public OrganizationRbacService(
        IOrganizationRoleStore roleStore,
        IMemberDirectoryReader memberDirectory,
        IMemberPermissionResolver permissionResolver,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(roleStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(permissionResolver);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _roleStore = roleStore;
        _memberDirectory = memberDirectory;
        _realtimeControl = realtimeControl;
        _timeProvider = timeProvider;
        _resolver = permissionResolver;
    }

    /// <inheritdoc />
    public Task<EffectivePermissionSet> ResolveEffectivePermissionsAsync(
        MemberRecord member,
        CancellationToken ct = default)
        => _resolver.ResolveEffectivePermissionsAsync(member, ct);

    /// <inheritdoc />
    public Task<EffectivePermissionSet> RefreshMemberPermissionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool forceEmptyWhenNoAssignments,
        CancellationToken ct = default)
        => _resolver.RefreshMemberPermissionsAsync(organizationId, memberId, forceEmptyWhenNoAssignments, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<EffectivePermissionSet>> RefreshMembersPermissionsAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
        => _resolver.RefreshMembersPermissionsAsync(organizationId, memberIds, ct);

    /// <inheritdoc />
    public ValueTask<EffectivePermissionSet?> RefreshPermissionsIfExpiredAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet currentPermissions,
        CancellationToken ct = default)
        => _resolver.RefreshPermissionsIfExpiredAsync(organizationId, memberId, currentPermissions, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationRoleDefinition>> ListRolesAsync(
        RequestContext context,
        CancellationToken ct = default)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _roleStore
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        return await _roleStore.ListOrganizationRolesAsync(context.OrganizationId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<UpsertOrganizationRoleOutcome> UpsertOrganizationRoleAsync(
        RequestContext context,
        UpsertOrganizationRoleCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!context.Permissions.HasPermission(Permissions.OrganizationRoleManage))
        {
            return new UpsertOrganizationRoleOutcome(OpStatus.Forbidden, default);
        }

        string slug = IdentityValidationPolicy.NormalizeSlug(command.Slug);
        if (!IdentityValidationPolicy.IsValidSlug(slug)
            || !IdentityValidationPolicy.TryNormalizeDisplayName(command.DisplayName, out string displayName)
            || command.Priority < RoleAuthorizationPolicy.MinCustomRolePriority
            || command.Priority > RoleAuthorizationPolicy.MaxCustomRolePriority)
        {
            return new UpsertOrganizationRoleOutcome(OpStatus.Invalid, default);
        }

        if (!RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, command.Priority))
        {
            return new UpsertOrganizationRoleOutcome(OpStatus.Forbidden, default);
        }

        if (command.Permissions.Count > RoleAuthorizationPolicy.MaxCustomRolePermissions
            || command.Inherits.Count > RoleAuthorizationPolicy.MaxCustomRoleInherits)
        {
            return new UpsertOrganizationRoleOutcome(OpStatus.Invalid, default);
        }

        List<string> validatedPermissions = [];
        for (int i = 0; i < command.Permissions.Count; i++)
        {
            string raw = command.Permissions[i];
            if (!Permissions.IsValidGrantEntry(raw))
            {
                return new UpsertOrganizationRoleOutcome(OpStatus.Invalid, default);
            }

            validatedPermissions.Add(raw.Trim().ToLowerInvariant());
        }

        List<string> normalizedInherits = [];
        HashSet<string> seenInherits = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < command.Inherits.Count; i++)
        {
            string parentSlug = IdentityValidationPolicy.NormalizeSlug(command.Inherits[i]);
            if (parentSlug.Length == 0 || !seenInherits.Add(parentSlug))
            {
                return new UpsertOrganizationRoleOutcome(OpStatus.Invalid, default);
            }

            normalizedInherits.Add(parentSlug);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _roleStore
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> existingRoles = await _roleStore
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        OrganizationRoleDefinition? existing = RoleAuthorizationPolicy.FindRoleBySlug(existingRoles, slug);
        if (existing is not null)
        {
            if (existing.IsSystem || !RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, existing.Priority))
            {
                return new UpsertOrganizationRoleOutcome(OpStatus.Forbidden, default);
            }
        }

        if (!RoleHierarchyCompiler.TryValidateCandidate(existingRoles, slug, normalizedInherits))
        {
            return new UpsertOrganizationRoleOutcome(OpStatus.Invalid, default);
        }

        OrganizationRoleDefinition candidate = new()
        {
            Id = existing?.Id ?? RoleId.NewVersion7(),
            OrganizationId = context.OrganizationId,
            Slug = slug,
            DisplayName = displayName,
            Priority = command.Priority,
            AuthorityTier = EffectivePermissionSet.MapPriorityToAuthorityTier(command.Priority),
            IsSystem = false,
            Permissions = validatedPermissions,
            Inherits = normalizedInherits,
            CreatedAt = existing?.CreatedAt ?? now,
        };

        List<OrganizationRoleDefinition> candidateCatalog = [.. existingRoles];
        bool replaced = false;
        for (int i = 0; i < candidateCatalog.Count; i++)
        {
            if (string.Equals(candidateCatalog[i].Slug, slug, StringComparison.OrdinalIgnoreCase))
            {
                candidateCatalog[i] = candidate;
                replaced = true;
                break;
            }
        }

        if (!replaced)
        {
            candidateCatalog.Add(candidate);
        }

        Dictionary<string, CompiledRole> compiledCandidate = RoleHierarchyCompiler.CompileCatalog(candidateCatalog);
        if (!RoleAuthorizationPolicy.CallerHoldsAllRolePermissions(context.Permissions, compiledCandidate[slug]))
        {
            return new UpsertOrganizationRoleOutcome(OpStatus.Forbidden, default);
        }

        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.CustomRoleUpserted,
            now,
            detailJson: AuditDetail.RoleUpserted(slug, command.Priority, validatedPermissions, normalizedInherits),
            targetKind: AuditTargetKind.Role,
            targetId: candidate.Id.Value);

        OrganizationRoleDefinition saved = await _roleStore
            .UpsertOrganizationRoleAsync(context.OrganizationId, candidate, audit, ct)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            IReadOnlyList<OrganizationRoleDefinition> updatedCatalog = await _roleStore
                .ListOrganizationRolesAsync(context.OrganizationId, ct)
                .ConfigureAwait(false);

            IReadOnlyList<RoleId> affectedRoleIds = RoleHierarchyCompiler.CollectTransitivelyAffectedRoleIds(updatedCatalog, slug);
            IReadOnlyList<MemberId> affectedMembers = await _roleStore
                .ListMembersByRolesAsync(context.OrganizationId, affectedRoleIds, now, ct)
                .ConfigureAwait(false);

            _ = await _resolver
                .RefreshMembersPermissionsAsync(context.OrganizationId, affectedMembers, ct)
                .ConfigureAwait(false);
        }

        return new UpsertOrganizationRoleOutcome(OpStatus.Ok, saved.Id);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteOrganizationRoleAsync(
        RequestContext context,
        string slug,
        CancellationToken ct = default)
    {
        if (!context.Permissions.HasPermission(Permissions.OrganizationRoleManage))
        {
            return OpStatus.Forbidden;
        }

        string normalized = IdentityValidationPolicy.NormalizeSlug(slug);
        if (normalized.Length == 0)
        {
            return OpStatus.Invalid;
        }

        IReadOnlyList<OrganizationRoleDefinition> existingRoles = await _roleStore
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        OrganizationRoleDefinition? target = RoleAuthorizationPolicy.FindRoleBySlug(existingRoles, normalized);
        if (target is null)
        {
            return OpStatus.NotFound;
        }

        Dictionary<string, CompiledRole> compiledCatalog = RoleHierarchyCompiler.CompileCatalog(existingRoles);
        if (target.IsSystem
            || !RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, target.Priority)
            || !RoleAuthorizationPolicy.CallerHoldsAllRolePermissions(context.Permissions, compiledCatalog[target.Slug]))
        {
            return OpStatus.Forbidden;
        }

        if (RoleHierarchyCompiler.HasDirectDependents(existingRoles, target.Slug))
        {
            return OpStatus.Conflict;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        IReadOnlyList<MemberId> affectedMembers = await _roleStore
            .ListMembersByRolesAsync(context.OrganizationId, [target.Id], now, ct)
            .ConfigureAwait(false);

        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.CustomRoleDeleted,
            now,
            detailJson: AuditDetail.RoleDeleted(target.Slug),
            targetKind: AuditTargetKind.Role,
            targetId: target.Id.Value);

        bool deleted = await _roleStore
            .DeleteCustomOrganizationRoleAsync(context.OrganizationId, normalized, audit, ct)
            .ConfigureAwait(false);

        if (!deleted)
        {
            return OpStatus.NotFound;
        }

        _ = await _resolver
            .RefreshMembersPermissionsAsync(context.OrganizationId, affectedMembers, ct)
            .ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetMemberRolesAsync(
        RequestContext context,
        MemberId targetMemberId,
        IReadOnlyList<string> roleSlugs,
        IReadOnlyList<DateTimeOffset?>? roleExpiresAtUtc = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleSlugs);

        if (!context.Permissions.HasPermission(Permissions.OrganizationRoleAssign))
        {
            return OpStatus.Forbidden;
        }

        if (targetMemberId.IsEmpty || roleSlugs.Count == 0)
        {
            return OpStatus.Invalid;
        }

        MemberRecord? targetMember = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, targetMemberId, ct)
            .ConfigureAwait(false);
        if (targetMember is null)
        {
            return OpStatus.NotFound;
        }

        EffectivePermissionSet targetCurrent = await this
            .ResolveEffectivePermissionsAsync(targetMember, ct)
            .ConfigureAwait(false);

        if (!RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, targetCurrent.MaxPriority)
            || !RoleAuthorizationPolicy.CallerHoldsAllEffectivePermissions(context.Permissions, targetCurrent))
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _roleStore
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> allRoles = await _roleStore
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        (OpStatus resolveStatus, List<MemberRoleAssignment> assignments, List<MemberAssignedRole> assignedRoles) =
            RoleAuthorizationPolicy.ResolveAssignableRoles(context.Permissions, allRoles, roleSlugs, roleExpiresAtUtc ?? [], now);

        if (resolveStatus != OpStatus.Ok)
        {
            return resolveStatus;
        }

        EffectivePermissionSet nextEffective = EffectivePermissionSet.FromAssignedRoles(assignedRoles, allRoles, now);

        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.MemberRolesUpdated,
            now,
            targetMemberId: targetMemberId,
            detailJson: AuditDetail.MemberRoles(roleSlugs));

        bool keepsOwnerRole = false;
        for (int i = 0; i < assignedRoles.Count; i++)
        {
            if (string.Equals(assignedRoles[i].Role.Slug, SystemRoleCatalog.OwnerSlug, StringComparison.Ordinal)
                && assignedRoles[i].IsLiveAt(now))
            {
                keepsOwnerRole = true;
                break;
            }
        }

        SetMemberRolesOutcome outcome = await _roleStore
            .SetMemberRolesAsync(
                context.OrganizationId,
                targetMemberId,
                assignments,
                nextEffective.ToSummaryRole(),
                nextEffective.ToSummaryCapabilities(),
                keepsOwnerRole,
                now,
                audit,
                ct)
            .ConfigureAwait(false);

        if (outcome.Status == MemberMutationStatus.Conflict)
        {
            return OpStatus.Conflict;
        }

        if (outcome.Status == MemberMutationStatus.NotFound)
        {
            return OpStatus.NotFound;
        }

        if (outcome.Status != MemberMutationStatus.Applied)
        {
            return OpStatus.Fault;
        }

        await _realtimeControl
            .NotifyMemberPermissionsChangedAsync(context.OrganizationId, targetMemberId, nextEffective, outcome.PermissionEpoch, ct)
            .ConfigureAwait(false);

        return OpStatus.Ok;
    }
}
