// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Abstractions.Identity.Roles;

/// <summary>
/// Application service managing organization system/custom RBAC roles, inheritance DAG validation,
/// permission-subset anti-escalation, time-boxed assignments, and live permission fan-out.
/// </summary>
public interface IOrganizationRbacService
{
    /// <summary>Lists all system and custom roles in <paramref name="context"/>'s organization.</summary>
    Task<IReadOnlyList<OrganizationRoleDefinition>> ListRolesAsync(
        RequestContext context,
        CancellationToken ct = default);

    /// <summary>
    /// Creates or updates an organization RBAC role with strict priority, inheritance DAG validation,
    /// permission-subset anti-escalation, and live fan-out to transitively affected members.
    /// </summary>
    Task<UpsertOrganizationRoleOutcome> UpsertOrganizationRoleAsync(
        RequestContext context,
        UpsertOrganizationRoleCommand command,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes a custom (non-system) RBAC role if unused as a parent, caller holds its permissions and
    /// strictly higher priority, and pushes live permission updates to affected members.
    /// </summary>
    Task<OpStatus> DeleteOrganizationRoleAsync(
        RequestContext context,
        string slug,
        long revision,
        CancellationToken ct = default);

    /// <summary>
    /// Replaces all RBAC roles assigned to <paramref name="targetMemberId"/> and pushes live permission updates.
    /// <paramref name="basedOn"/> are the grants the caller saw; the change is refused when the stored ones differ. The
    /// wire handler always passes them; <see langword="null"/> replaces whatever is stored.
    /// </summary>
    Task<OpStatus> SetMemberRolesAsync(
        RequestContext context,
        MemberId targetMemberId,
        IReadOnlyList<string> roleSlugs,
        IReadOnlyList<DateTimeOffset?>? roleExpiresAtUtc = null,
        IReadOnlyList<MemberRoleGrant>? basedOn = null,
        CancellationToken ct = default);
}
