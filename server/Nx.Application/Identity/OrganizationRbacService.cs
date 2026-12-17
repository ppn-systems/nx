// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Manages organization system/custom RBAC roles, inheritance DAG validation, permission-subset
/// anti-escalation, time-boxed assignments, and live permission fan-out.
/// </summary>
public sealed class OrganizationRbacService : IOrganizationRbacService
{
    private readonly IIdentityStore _store;
    private readonly IRealtimePublisher _realtime;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="OrganizationRbacService"/>.</summary>
    public OrganizationRbacService(
        IIdentityStore store,
        IRealtimePublisher realtime,
        IIdGenerator ids,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _realtime = realtime;
        _ids = ids;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Resolves the effective RBAC permission set for <paramref name="member"/>,
    /// evaluating inheritance and filtering expired time-boxed role assignments.
    /// </summary>
    public async Task<EffectivePermissionSet> ResolveEffectivePermissionsAsync(
        MemberRecord member,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);

        IReadOnlyList<MemberAssignedRole> assignments = await _store
            .ListMemberRoleAssignmentsAsync(member.OrganizationId, member.Id, ct)
            .ConfigureAwait(false);

        if (assignments.Count > 0)
        {
            IReadOnlyList<OrganizationRoleDefinition> catalog = await _store
                .ListOrganizationRolesAsync(member.OrganizationId, ct)
                .ConfigureAwait(false);

            return EffectivePermissionSet.FromAssignedRoles(assignments, catalog, _timeProvider.GetUtcNow());
        }

        return SystemRoleCatalog.CompileFallback(member.OrganizationId, member.Role, member.Capabilities);
    }

    /// <summary>
    /// Recomputes live permissions for <paramref name="memberId"/>, updates summary columns + epoch,
    /// and pushes <c>MemberPermissionsChanged</c> to connected sessions.
    /// </summary>
    public async Task<EffectivePermissionSet> RefreshMemberPermissionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool forceEmptyWhenNoAssignments,
        CancellationToken ct = default)
    {
        IReadOnlyList<MemberAssignedRole> assignments = await _store
            .ListMemberRoleAssignmentsAsync(organizationId, memberId, ct)
            .ConfigureAwait(false);

        EffectivePermissionSet next;
        if (assignments.Count > 0)
        {
            IReadOnlyList<OrganizationRoleDefinition> catalog = await _store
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
            MemberRecord? member = await _store.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false);
            next = member is not null
                ? SystemRoleCatalog.CompileFallback(organizationId, member.Role, member.Capabilities)
                : EffectivePermissionSet.Empty;
        }

        int newEpoch = await _store
            .UpdateMemberRoleSummaryAndBumpEpochAsync(
                organizationId,
                memberId,
                next.ToSummaryRole(),
                next.ToSummaryCapabilities(),
                ct)
            .ConfigureAwait(false);

        await _realtime
            .NotifyMemberPermissionsChangedAsync(organizationId, memberId, next, newEpoch, ct)
            .ConfigureAwait(false);

        return next;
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

    /// <summary>Lists all system and custom roles in <paramref name="context"/>'s organization.</summary>
    public async Task<IReadOnlyList<OrganizationRoleDefinition>> ListRolesAsync(
        RequestContext context,
        CancellationToken ct = default)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _store
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        return await _store.ListOrganizationRolesAsync(context.OrganizationId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates or updates a custom RBAC role with strict priority, inheritance DAG validation,
    /// permission-subset anti-escalation, and live fan-out to transitively affected members.
    /// </summary>
    public async Task<UpsertCustomRoleOutcome> UpsertCustomRoleAsync(
        RequestContext context,
        UpsertCustomRoleCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!context.Permissions.HasPermission(Permissions.OrganizationRoleManage))
        {
            return new UpsertCustomRoleOutcome(RbacOperationStatus.Forbidden, default);
        }

        string slug = NormalizeSlug(command.Slug);
        if (slug.Length is < 2 or > 48
            || string.IsNullOrWhiteSpace(command.DisplayName)
            || command.DisplayName.Trim().Length > 80
            || command.Priority < 1
            || command.Priority >= 255)
        {
            return new UpsertCustomRoleOutcome(RbacOperationStatus.Invalid, default);
        }

        if (!HasStrictPriorityAuthority(context.Permissions, command.Priority))
        {
            return new UpsertCustomRoleOutcome(RbacOperationStatus.Forbidden, default);
        }

        List<string> validatedPermissions = [];
        for (int i = 0; i < command.Permissions.Count; i++)
        {
            string raw = command.Permissions[i];
            if (!Permissions.IsValidGrantEntry(raw))
            {
                return new UpsertCustomRoleOutcome(RbacOperationStatus.Invalid, default);
            }

            validatedPermissions.Add(raw.Trim().ToLowerInvariant());
        }

        List<string> normalizedInherits = [];
        HashSet<string> seenInherits = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < command.Inherits.Count; i++)
        {
            string parentSlug = NormalizeSlug(command.Inherits[i]);
            if (parentSlug.Length == 0 || !seenInherits.Add(parentSlug))
            {
                return new UpsertCustomRoleOutcome(RbacOperationStatus.Invalid, default);
            }

            normalizedInherits.Add(parentSlug);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _store
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> existingRoles = await _store
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        OrganizationRoleDefinition? existing = FindRoleBySlug(existingRoles, slug);
        if (existing is not null)
        {
            if (existing.IsSystem || !HasStrictPriorityAuthority(context.Permissions, existing.Priority))
            {
                return new UpsertCustomRoleOutcome(RbacOperationStatus.Forbidden, default);
            }
        }

        if (!RoleHierarchyCompiler.TryValidateCandidate(existingRoles, slug, normalizedInherits))
        {
            return new UpsertCustomRoleOutcome(RbacOperationStatus.Invalid, default);
        }

        OrganizationRoleDefinition candidate = new()
        {
            Id = existing?.Id ?? new RoleId(_ids.NewId()),
            OrganizationId = context.OrganizationId,
            Slug = slug,
            DisplayName = command.DisplayName.Trim(),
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
        if (!CallerHoldsAllRolePermissions(context.Permissions, compiledCandidate[slug]))
        {
            return new UpsertCustomRoleOutcome(RbacOperationStatus.Forbidden, default);
        }

        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = _ids.NewId(),
            ActorMemberId = context.MemberId,
            Action = AuditActionKind.CustomRoleUpserted,
            CreatedAt = now,
        };

        OrganizationRoleDefinition saved = await _store
            .UpsertOrganizationRoleAsync(context.OrganizationId, candidate, audit, ct)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            IReadOnlyList<OrganizationRoleDefinition> updatedCatalog = await _store
                .ListOrganizationRolesAsync(context.OrganizationId, ct)
                .ConfigureAwait(false);

            IReadOnlyList<RoleId> affectedRoleIds = RoleHierarchyCompiler.CollectTransitivelyAffectedRoleIds(updatedCatalog, slug);
            IReadOnlyList<MemberId> affectedMembers = await _store
                .ListMembersByRolesAsync(context.OrganizationId, affectedRoleIds, now, ct)
                .ConfigureAwait(false);

            for (int i = 0; i < affectedMembers.Count; i++)
            {
                _ = await this
                    .RefreshMemberPermissionsAsync(context.OrganizationId, affectedMembers[i], forceEmptyWhenNoAssignments: true, ct)
                    .ConfigureAwait(false);
            }
        }

        return new UpsertCustomRoleOutcome(RbacOperationStatus.Ok, saved.Id);
    }

    /// <summary>
    /// Deletes a custom (non-system) RBAC role if unused as a parent, caller holds its permissions and
    /// strictly higher priority, and pushes live permission updates to affected members.
    /// </summary>
    public async Task<RbacOperationStatus> DeleteCustomRoleAsync(
        RequestContext context,
        string slug,
        CancellationToken ct = default)
    {
        if (!context.Permissions.HasPermission(Permissions.OrganizationRoleManage))
        {
            return RbacOperationStatus.Forbidden;
        }

        string normalized = NormalizeSlug(slug);
        if (normalized.Length == 0)
        {
            return RbacOperationStatus.Invalid;
        }

        IReadOnlyList<OrganizationRoleDefinition> existingRoles = await _store
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        OrganizationRoleDefinition? target = FindRoleBySlug(existingRoles, normalized);
        if (target is null)
        {
            return RbacOperationStatus.NotFound;
        }

        Dictionary<string, CompiledRole> compiledCatalog = RoleHierarchyCompiler.CompileCatalog(existingRoles);
        if (target.IsSystem
            || !HasStrictPriorityAuthority(context.Permissions, target.Priority)
            || !CallerHoldsAllRolePermissions(context.Permissions, compiledCatalog[target.Slug]))
        {
            return RbacOperationStatus.Forbidden;
        }

        if (RoleHierarchyCompiler.HasDirectDependents(existingRoles, target.Slug))
        {
            return RbacOperationStatus.Conflict;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        IReadOnlyList<MemberId> affectedMembers = await _store
            .ListMembersByRolesAsync(context.OrganizationId, [target.Id], now, ct)
            .ConfigureAwait(false);

        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = _ids.NewId(),
            ActorMemberId = context.MemberId,
            Action = AuditActionKind.CustomRoleDeleted,
            CreatedAt = now,
        };

        bool deleted = await _store
            .DeleteCustomOrganizationRoleAsync(context.OrganizationId, normalized, audit, ct)
            .ConfigureAwait(false);

        if (!deleted)
        {
            return RbacOperationStatus.NotFound;
        }

        for (int i = 0; i < affectedMembers.Count; i++)
        {
            _ = await this
                .RefreshMemberPermissionsAsync(context.OrganizationId, affectedMembers[i], forceEmptyWhenNoAssignments: true, ct)
                .ConfigureAwait(false);
        }

        return RbacOperationStatus.Ok;
    }

    /// <summary>Replaces all RBAC roles assigned to <paramref name="targetMemberId"/> and pushes live permission updates.</summary>
    public async Task<RbacOperationStatus> SetMemberRolesAsync(
        RequestContext context,
        MemberId targetMemberId,
        IReadOnlyList<string> roleSlugs,
        IReadOnlyList<DateTimeOffset?>? roleExpiresAtUtc = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleSlugs);

        if (!context.Permissions.HasPermission(Permissions.OrganizationRoleAssign))
        {
            return RbacOperationStatus.Forbidden;
        }

        if (targetMemberId.IsEmpty || roleSlugs.Count == 0)
        {
            return RbacOperationStatus.Invalid;
        }

        MemberRecord? targetMember = await _store
            .GetMemberAsync(context.OrganizationId, targetMemberId, ct)
            .ConfigureAwait(false);
        if (targetMember is null)
        {
            return RbacOperationStatus.NotFound;
        }

        EffectivePermissionSet targetCurrent = await this
            .ResolveEffectivePermissionsAsync(targetMember, ct)
            .ConfigureAwait(false);

        if (!HasStrictPriorityAuthority(context.Permissions, targetCurrent.MaxPriority)
            || !CallerHoldsAllEffectivePermissions(context.Permissions, targetCurrent))
        {
            return RbacOperationStatus.Forbidden;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _store
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> allRoles = await _store
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        (RbacOperationStatus resolveStatus, List<MemberRoleAssignment> assignments, List<MemberAssignedRole> assignedRoles) =
            ResolveAssignableRoles(context.Permissions, allRoles, roleSlugs, roleExpiresAtUtc ?? [], now);

        if (resolveStatus != RbacOperationStatus.Ok)
        {
            return resolveStatus;
        }

        EffectivePermissionSet nextEffective = EffectivePermissionSet.FromAssignedRoles(assignedRoles, allRoles, now);

        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = _ids.NewId(),
            ActorMemberId = context.MemberId,
            TargetMemberId = targetMemberId,
            Action = AuditActionKind.MemberRolesUpdated,
            CreatedAt = now,
        };

        int newEpoch = await _store
            .SetMemberRolesAsync(
                context.OrganizationId,
                targetMemberId,
                assignments,
                nextEffective.ToSummaryRole(),
                nextEffective.ToSummaryCapabilities(),
                audit,
                ct)
            .ConfigureAwait(false);

        await _realtime
            .NotifyMemberPermissionsChangedAsync(context.OrganizationId, targetMemberId, nextEffective, newEpoch, ct)
            .ConfigureAwait(false);

        return RbacOperationStatus.Ok;
    }

    internal static (RbacOperationStatus Status, List<MemberRoleAssignment> Assignments, List<MemberAssignedRole> AssignedRoles) ResolveAssignableRoles(
        EffectivePermissionSet callerPermissions,
        IReadOnlyList<OrganizationRoleDefinition> catalog,
        IReadOnlyList<string> requestedSlugs,
        IReadOnlyList<DateTimeOffset?>? requestedExpiresAtUtc,
        DateTimeOffset nowUtc)
    {
        bool hasExpiryArray = requestedExpiresAtUtc is not null && requestedExpiresAtUtc.Count > 0;
        if (hasExpiryArray && requestedExpiresAtUtc!.Count != requestedSlugs.Count)
        {
            return (RbacOperationStatus.Invalid, [], []);
        }

        Dictionary<string, CompiledRole> compiledCatalog = RoleHierarchyCompiler.CompileCatalog(catalog);
        List<MemberRoleAssignment> assignments = [];
        List<MemberAssignedRole> assignedRoles = [];
        HashSet<RoleId> seen = [];

        for (int i = 0; i < requestedSlugs.Count; i++)
        {
            string slug = NormalizeSlug(requestedSlugs[i]);
            OrganizationRoleDefinition? match = FindRoleBySlug(catalog, slug);
            if (match is null)
            {
                return (RbacOperationStatus.Invalid, [], []);
            }

            DateTimeOffset? expiresAt = hasExpiryArray ? requestedExpiresAtUtc![i] : null;
            if (expiresAt is { } exp && exp <= nowUtc)
            {
                return (RbacOperationStatus.Invalid, [], []);
            }

            if (!HasStrictPriorityAuthority(callerPermissions, match.Priority)
                || !CallerHoldsAllRolePermissions(callerPermissions, compiledCatalog[match.Slug]))
            {
                return (RbacOperationStatus.Forbidden, [], []);
            }

            if (seen.Add(match.Id))
            {
                assignments.Add(new MemberRoleAssignment(match.Id, expiresAt));
                assignedRoles.Add(new MemberAssignedRole(match, expiresAt));
            }
        }

        if (assignments.Count == 0)
        {
            return (RbacOperationStatus.Invalid, [], []);
        }

        return (RbacOperationStatus.Ok, assignments, assignedRoles);
    }

    internal static bool IsStandingOwner(EffectivePermissionSet permissions)
        => permissions.MaxPriority >= 255 && permissions.HasWildcardAll;

    internal static bool HasStrictPriorityAuthority(EffectivePermissionSet callerPermissions, short targetPriority)
        => IsStandingOwner(callerPermissions) || targetPriority < callerPermissions.MaxPriority;

    internal static bool CallerHoldsAllRolePermissions(EffectivePermissionSet callerPermissions, CompiledRole targetRole)
    {
        if (IsStandingOwner(callerPermissions))
        {
            return true;
        }

        if (targetRole.HasWildcardAll && !callerPermissions.HasWildcardAll)
        {
            return false;
        }

        foreach (string exact in targetRole.ExactPermissions)
        {
            if (!callerPermissions.HasPermission(exact))
            {
                return false;
            }
        }

        for (int i = 0; i < targetRole.WildcardPrefixes.Length; i++)
        {
            string prefix = targetRole.WildcardPrefixes[i];
            foreach (string known in Permissions.AllNodes)
            {
                if (!Permissions.IsSensitiveExplicitOnly(known)
                    && known.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && !callerPermissions.HasPermission(known))
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static bool CallerHoldsAllEffectivePermissions(
        EffectivePermissionSet callerPermissions,
        EffectivePermissionSet targetEffective)
    {
        if (IsStandingOwner(callerPermissions))
        {
            return true;
        }

        if (targetEffective.HasWildcardAll && !callerPermissions.HasWildcardAll)
        {
            return false;
        }

        for (int i = 0; i < targetEffective.FlattenedPermissions.Length; i++)
        {
            if (!callerPermissions.HasPermission(targetEffective.FlattenedPermissions[i]))
            {
                return false;
            }
        }

        return true;
    }

    internal static string NormalizeSlug(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim().ToLowerInvariant();

    private static OrganizationRoleDefinition? FindRoleBySlug(IReadOnlyList<OrganizationRoleDefinition> roles, string slug)
    {
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, slug, StringComparison.OrdinalIgnoreCase))
            {
                return roles[i];
            }
        }

        return null;
    }
}
