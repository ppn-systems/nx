// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity.Audit;

/// <summary>PostgreSQL <see cref="IIdentityAuditWriter"/>: one tenant-pinned transaction per appended entry.</summary>
public sealed class PostgresIdentityAuditWriter : IIdentityAuditWriter
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresIdentityAuditWriter"/>.</summary>
    public PostgresIdentityAuditWriter(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task AppendAsync(OrganizationId organizationId, AuditLogEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, entry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }
}
