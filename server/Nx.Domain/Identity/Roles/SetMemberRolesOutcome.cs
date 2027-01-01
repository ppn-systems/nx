// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identity.Members;

namespace Nx.Domain.Identity.Roles;

/// <summary>Result of replacing a member's role assignments atomically in the persistence layer.</summary>
/// <param name="Status">
/// <see cref="MemberMutationStatus.Applied"/> (roles, summary and audit row committed; <paramref name="PermissionEpoch"/> is the new epoch),
/// <see cref="MemberMutationStatus.NotFound"/> (the target does not exist in the organization; nothing written),
/// <see cref="MemberMutationStatus.Stale"/> (the stored grants are not the ones the change was based on; nothing written),
/// <see cref="MemberMutationStatus.CatalogChanged"/> (the role catalog is not the one the change was decided on; nothing written) or
/// <see cref="MemberMutationStatus.Conflict"/> (the change would remove the last active owner; nothing written).
/// </param>
/// <param name="PermissionEpoch">The new <c>permission_epoch</c> when applied; <c>0</c> otherwise.</param>
/// <param name="Permissions">The set that was written, computed inside the same transaction; <see langword="null"/> unless applied.</param>
public readonly record struct SetMemberRolesOutcome(
    MemberMutationStatus Status,
    int PermissionEpoch,
    EffectivePermissionSet? Permissions = null);
