// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Common;
using Nx.Domain.Identity.Audit;

namespace Nx.Abstractions.Identity;

/// <summary>Application service exposing the organization audit log to holders of <c>compliance.audit.read</c>.</summary>
public interface IAuditLogService
{
    /// <summary>
    /// Lists one page of audit entries; <c>HasMore</c> is true when entries remain in the direction asked, and
    /// <c>Total</c> counts all that the filters match for this caller.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<AuditLogListItem> Items, bool HasMore, PageTotal Total)> ListAsync(
        RequestContext context,
        AuditLogQuery query,
        CancellationToken ct = default);
}
