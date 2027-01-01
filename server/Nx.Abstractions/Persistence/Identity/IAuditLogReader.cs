// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Segregated read-only persistence port for organization-scoped identity audit logs.
/// </summary>
public interface IAuditLogReader
{
    /// <summary>
    /// Lists audit entries strictly inside <paramref name="organizationId"/>, newest first, filtered and
    /// keyset-paged by <paramref name="query"/>. The store clamps <see cref="AuditLogQuery.Limit"/> to 1..100.
    /// With <see cref="AuditLogQuery.AfterId"/> they are the entries closest above it, newest first too. The total counts
    /// what the filters match without the cursor, by the same rules on staff records and the file library.
    /// <see cref="AuditLogListItem.TargetMemberDisplayName"/> carries the target member's name or, for a role,
    /// organization unit, tag or shared quick reply target, its current name in the same organization.
    /// </summary>
    Task<AuditLogPage> ListAuditLogAsync(
        OrganizationId organizationId,
        AuditLogQuery query,
        CancellationToken ct = default);
}
