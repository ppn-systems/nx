// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Server.TestDoubles.Identity;

/// <summary>The entries of a page of the audit log, for tests that do not ask for the total.</summary>
public static class AuditEntries
{
    /// <summary>Lists the entries of one page.</summary>
    public static async Task<IReadOnlyList<AuditLogListItem>> ListAuditEntriesAsync(
        this IAuditLogReader reader,
        OrganizationId organizationId,
        AuditLogQuery query,
        CancellationToken ct = default)
    {
        System.ArgumentNullException.ThrowIfNull(reader);
        return (await reader.ListAuditLogAsync(organizationId, query, ct).ConfigureAwait(false)).Items;
    }
}
