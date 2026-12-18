// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>Result of replacing a member's role assignments atomically in the persistence layer.</summary>
/// <param name="Status">
/// <see cref="MemberMutationStatus.Applied"/> (roles, summary and audit row committed; <paramref name="PermissionEpoch"/> is the new epoch),
/// <see cref="MemberMutationStatus.NotFound"/> (the target does not exist in the organization; nothing written) or
/// <see cref="MemberMutationStatus.Conflict"/> (the change would remove the last active owner; nothing written).
/// </param>
/// <param name="PermissionEpoch">The new <c>permission_epoch</c> when applied; <c>0</c> otherwise.</param>
public readonly record struct SetMemberRolesOutcome(MemberMutationStatus Status, int PermissionEpoch);
