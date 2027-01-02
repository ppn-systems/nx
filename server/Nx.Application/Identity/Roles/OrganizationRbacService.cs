// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity.Roles;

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
            || command.BaseRevision < 0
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
        HashSet<string> seenPermissions = new(StringComparer.Ordinal);
        for (int i = 0; i < command.Permissions.Count; i++)
        {
            string raw = command.Permissions[i];
            if (!Permissions.IsValidGrantEntry(raw))
            {
                return new UpsertOrganizationRoleOutcome(OpStatus.Invalid, default);
            }

            string permission = raw.Trim().ToLowerInvariant();
            if (seenPermissions.Add(permission))
            {
                validatedPermissions.Add(permission);
            }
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

        return await RoleCatalogDecision.WriteAsync(
            _roleStore,
            context.OrganizationId,
            (existingRoles, stamp) => this.UpsertOnCatalogAsync(context, command, slug, displayName, validatedPermissions, normalizedInherits, existingRoles, stamp, now, ct),
            new UpsertOrganizationRoleOutcome(OpStatus.Stale, default),
            ct).ConfigureAwait(false);
    }

    private async Task<(bool CatalogChanged, UpsertOrganizationRoleOutcome Result)> UpsertOnCatalogAsync(
        RequestContext context,
        UpsertOrganizationRoleCommand command,
        string slug,
        string displayName,
        List<string> validatedPermissions,
        List<string> normalizedInherits,
        IReadOnlyList<OrganizationRoleDefinition> existingRoles,
        RoleCatalogStamp stamp,
        DateTimeOffset now,
        CancellationToken ct)
    {
        OrganizationRoleDefinition? existing = RoleAuthorizationPolicy.FindRoleBySlug(existingRoles, slug);
        if (existing is not null)
        {
            if (existing.IsSystem || !RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, existing.Priority))
            {
                return (false, new UpsertOrganizationRoleOutcome(OpStatus.Forbidden, default));
            }
        }
        else if (command.BaseRevision != 0)
        {
            return (false, new UpsertOrganizationRoleOutcome(OpStatus.NotFound, default));
        }

        if (existing is not null && existing.Revision != command.BaseRevision)
        {
            return (false, new UpsertOrganizationRoleOutcome(OpStatus.Stale, default));
        }

        // The role as stored, not only as it would become: stripping an owner-only role is a change of who sees staff records or the files.
        if (existing is not null
            && !RoleAuthorizationPolicy.IsStandingOwner(context.Permissions)
            && RoleAuthorizationPolicy.IsOwnerOnlyRole(RoleHierarchyCompiler.CompileCatalog(existingRoles)[existing.Slug]))
        {
            return (false, new UpsertOrganizationRoleOutcome(OpStatus.Forbidden, default));
        }

        // Safe against a creation at the same moment: the store refuses a write decided on a catalog that changed.
        if (existing is null && existingRoles.Count(static r => !r.IsSystem) >= RoleAuthorizationPolicy.MaxCustomRoles)
        {
            return (false, new UpsertOrganizationRoleOutcome(OpStatus.Conflict, default));
        }

        if (!RoleHierarchyCompiler.TryValidateCandidate(existingRoles, slug, normalizedInherits))
        {
            return (false, new UpsertOrganizationRoleOutcome(OpStatus.Invalid, default));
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
            Revision = command.BaseRevision,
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
            return (false, new UpsertOrganizationRoleOutcome(OpStatus.Forbidden, default));
        }

        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.CustomRoleUpserted,
            now,
            detailJson: RoleAuditDetail.RoleUpserted(slug, command.Priority, validatedPermissions, normalizedInherits),
            targetKind: AuditTargetKind.Role,
            targetId: candidate.Id.Value);

        (bool catalogChanged, OrganizationRoleDefinition? saved) = await _roleStore
            .UpsertOrganizationRoleAsync(context.OrganizationId, candidate, audit, stamp, ct)
            .ConfigureAwait(false);
        if (catalogChanged)
        {
            return (true, new UpsertOrganizationRoleOutcome(OpStatus.Stale, default));
        }

        // Written since it was read above; the store compares inside the lock.
        if (saved is null)
        {
            return (false, new UpsertOrganizationRoleOutcome(OpStatus.Stale, default));
        }

        if (existing is not null)
        {
            IReadOnlyList<RoleId> affectedRoleIds = RoleHierarchyCompiler.CollectTransitivelyAffectedRoleIds(candidateCatalog, slug);
            IReadOnlyList<MemberId> affectedMembers = await _roleStore
                .ListMembersByRolesAsync(context.OrganizationId, affectedRoleIds, now, ct)
                .ConfigureAwait(false);

            _ = await _resolver
                .RefreshMembersPermissionsAsync(context.OrganizationId, affectedMembers, ct)
                .ConfigureAwait(false);
        }

        return (false, new UpsertOrganizationRoleOutcome(OpStatus.Ok, saved.Id));
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteOrganizationRoleAsync(
        RequestContext context,
        string slug,
        long revision,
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

        return await RoleCatalogDecision.WriteAsync(
            _roleStore,
            context.OrganizationId,
            (existingRoles, stamp) => this.DeleteOnCatalogAsync(context, normalized, revision, existingRoles, stamp, ct),
            OpStatus.Stale,
            ct).ConfigureAwait(false);
    }

    private async Task<(bool CatalogChanged, OpStatus Result)> DeleteOnCatalogAsync(
        RequestContext context,
        string normalized,
        long revision,
        IReadOnlyList<OrganizationRoleDefinition> existingRoles,
        RoleCatalogStamp stamp,
        CancellationToken ct)
    {
        OrganizationRoleDefinition? target = RoleAuthorizationPolicy.FindRoleBySlug(existingRoles, normalized);
        if (target is null)
        {
            return (false, OpStatus.NotFound);
        }

        Dictionary<string, CompiledRole> compiledCatalog = RoleHierarchyCompiler.CompileCatalog(existingRoles);
        if (target.IsSystem
            || !RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, target.Priority)
            || !RoleAuthorizationPolicy.CallerHoldsAllRolePermissions(context.Permissions, compiledCatalog[target.Slug]))
        {
            return (false, OpStatus.Forbidden);
        }

        if (target.Revision != revision)
        {
            return (false, OpStatus.Stale);
        }

        if (RoleHierarchyCompiler.HasDirectDependents(existingRoles, target.Slug))
        {
            return (false, OpStatus.Conflict);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.CustomRoleDeleted,
            now,
            detailJson: RoleAuditDetail.RoleDeleted(target.Slug),
            targetKind: AuditTargetKind.Role,
            targetId: target.Id.Value);

        (bool catalogChanged, IReadOnlyList<MemberId>? affectedMembers) = await _roleStore
            .DeleteCustomOrganizationRoleAsync(context.OrganizationId, target.Id, normalized, revision, now, audit, stamp, ct)
            .ConfigureAwait(false);
        if (catalogChanged)
        {
            return (true, OpStatus.Stale);
        }

        if (affectedMembers is null)
        {
            return (false, OpStatus.Stale);
        }

        _ = await _resolver
            .RefreshMembersPermissionsAsync(context.OrganizationId, affectedMembers, ct)
            .ConfigureAwait(false);

        return (false, OpStatus.Ok);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetMemberRolesAsync(
        RequestContext context,
        MemberId targetMemberId,
        IReadOnlyList<string> roleSlugs,
        IReadOnlyList<DateTimeOffset?>? roleExpiresAtUtc = null,
        IReadOnlyList<MemberRoleGrant>? basedOn = null,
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

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _roleStore
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        return await RoleCatalogDecision.WriteAsync(
            _roleStore,
            context.OrganizationId,
            (allRoles, stamp) => this.SetRolesOnCatalogAsync(context, targetMemberId, roleSlugs, roleExpiresAtUtc, basedOn, allRoles, stamp, now, ct),
            OpStatus.Stale,
            ct).ConfigureAwait(false);
    }

    private async Task<(bool CatalogChanged, OpStatus Result)> SetRolesOnCatalogAsync(
        RequestContext context,
        MemberId targetMemberId,
        IReadOnlyList<string> roleSlugs,
        IReadOnlyList<DateTimeOffset?>? roleExpiresAtUtc,
        IReadOnlyList<MemberRoleGrant>? basedOn,
        IReadOnlyList<OrganizationRoleDefinition> allRoles,
        RoleCatalogStamp stamp,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // Read after the catalog: the target's roles are part of the decision, and the write's stamp covers a later change.
        MemberRecord? targetMember = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, targetMemberId, ct)
            .ConfigureAwait(false);
        if (targetMember is null)
        {
            return (false, OpStatus.NotFound);
        }

        OpStatus authority = await MemberTargetAuthorityGuard.RequireAuthorityOverAsync(_resolver, context.Permissions, targetMember, ct)
            .ConfigureAwait(false);
        if (authority != OpStatus.Ok)
        {
            return (false, authority);
        }

        if (basedOn is not null)
        {
            (roleSlugs, roleExpiresAtUtc) = DropCarriedExpired(roleSlugs, roleExpiresAtUtc, basedOn, now);

            // A role the member held was deleted since it was read: that is a change by somebody else, not bad input.
            if (NamesDeletedRole(roleSlugs, basedOn, allRoles))
            {
                return (false, OpStatus.Stale);
            }
        }

        AssignableRolesResolution resolution =
            RoleAuthorizationPolicy.ResolveAssignableRoles(context.Permissions, allRoles, roleSlugs, roleExpiresAtUtc ?? [], now);

        if (resolution.Status != OpStatus.Ok)
        {
            return (false, resolution.Status);
        }

        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.MemberRolesUpdated,
            now,
            targetMemberId: targetMemberId,
            detailJson: RoleAuditDetail.MemberRoles(roleSlugs));

        bool keepsPermanentOwnerRole = RoleAuthorizationPolicy.KeepsPermanentOwnerRole(resolution.AssignedRoles);

        SetMemberRolesOutcome outcome = await _roleStore
            .SetMemberRolesAsync(
                context.OrganizationId,
                targetMemberId,
                resolution.Assignments,
                keepsPermanentOwnerRole,
                now,
                audit,
                basedOn,
                stamp,
                ct)
            .ConfigureAwait(false);

        if (outcome.Status == MemberMutationStatus.CatalogChanged)
        {
            return (true, OpStatus.Stale);
        }

        if (outcome.Status == MemberMutationStatus.Stale)
        {
            return (false, OpStatus.Stale);
        }

        if (outcome.Status == MemberMutationStatus.Conflict)
        {
            return (false, OpStatus.Conflict);
        }

        if (outcome.Status == MemberMutationStatus.NotFound)
        {
            return (false, OpStatus.NotFound);
        }

        if (outcome.Status != MemberMutationStatus.Applied || outcome.Permissions is null)
        {
            return (false, OpStatus.Fault);
        }

        await _realtimeControl
            .NotifyMemberPermissionsChangedAsync(context.OrganizationId, targetMemberId, outcome.Permissions, outcome.PermissionEpoch, ct)
            .ConfigureAwait(false);

        return (false, OpStatus.Ok);
    }

    private static bool NamesDeletedRole(
        IReadOnlyList<string> slugs,
        IReadOnlyList<MemberRoleGrant> basedOn,
        IReadOnlyList<OrganizationRoleDefinition> catalog)
    {
        foreach (string slug in slugs)
        {
            string normalized = IdentityValidationPolicy.NormalizeSlug(slug);
            if (RoleAuthorizationPolicy.FindRoleBySlug(catalog, normalized) is null
                && basedOn.Any(g => string.Equals(g.Slug, normalized, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    // A role the caller saw and sends back unchanged may have ended meanwhile: it is left out, not refused.
    private static (IReadOnlyList<string> Slugs, IReadOnlyList<DateTimeOffset?>? ExpiresAtUtc) DropCarriedExpired(
        IReadOnlyList<string> slugs,
        IReadOnlyList<DateTimeOffset?>? expiresAtUtc,
        IReadOnlyList<MemberRoleGrant> basedOn,
        DateTimeOffset nowUtc)
    {
        if (expiresAtUtc is null || expiresAtUtc.Count != slugs.Count)
        {
            return (slugs, expiresAtUtc);
        }

        List<string> keptSlugs = new(slugs.Count);
        List<DateTimeOffset?> keptExpiries = new(slugs.Count);
        for (int i = 0; i < slugs.Count; i++)
        {
            MemberRoleGrant grant = new(IdentityValidationPolicy.NormalizeSlug(slugs[i]), expiresAtUtc[i]);
            if (grant.IsLiveAt(nowUtc) || !basedOn.Contains(grant))
            {
                keptSlugs.Add(slugs[i]);
                keptExpiries.Add(expiresAtUtc[i]);
            }
        }

        return (keptSlugs, keptExpiries);
    }
}
