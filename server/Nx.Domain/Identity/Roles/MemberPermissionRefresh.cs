// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Roles;

/// <summary>One member whose stored role summary was computed and written together with a <c>permission_epoch</c> bump.</summary>
/// <param name="MemberId">The member.</param>
/// <param name="Permissions">
/// The set computed from the committed assignments and role catalog; <see langword="null"/> when the member has no
/// assignment and the stored summary was kept.
/// </param>
/// <param name="PermissionEpoch">The epoch written with it. A higher epoch always belongs to a later state.</param>
public readonly record struct MemberPermissionRefresh(
    MemberId MemberId,
    EffectivePermissionSet? Permissions,
    int PermissionEpoch);
