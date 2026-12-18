// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Segregated read-only persistence port for organization-scoped identity audit logs.
/// </summary>
public interface IIdentityAuditReader
{
    /// <summary>Lists recent audit log entries strictly inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<AuditLogEntry>> ListAuditLogsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default);
}
