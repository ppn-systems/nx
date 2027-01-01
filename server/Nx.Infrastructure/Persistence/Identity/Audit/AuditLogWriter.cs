// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity.Audit;

/// <summary>
/// Writes audit log rows inside an already-open <see cref="OrganizationDbSession"/> transaction; shared by every identity store.
/// It is not the implementation of <c>IAuditLogWriter</c>: that is <see cref="PostgresAuditLogWriter"/>, which opens a session of its own.
/// </summary>
internal static class AuditLogWriter
{
    internal static async Task InsertAuditLogAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        AuditLogEntry auditEntry,
        CancellationToken ct)
    {
        using NpgsqlCommand auditCmd = new(AuditLogSql.InsertAuditLog, db.Connection, db.Transaction);
        _ = auditCmd.Parameters.AddWithValue(organizationId.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.Id);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.ActorMemberId is { } actor ? actor.Value : DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.TargetMemberId is { } target ? target.Value : DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.TargetSessionId is { } sess ? sess.Value : DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue((short)auditEntry.Action);
        _ = auditCmd.Parameters.AddWithValue((object?)auditEntry.DetailJson ?? DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.CreatedAt);
        _ = auditCmd.Parameters.AddWithValue((short)auditEntry.TargetKind);
        _ = auditCmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = auditEntry.TargetId is { } tid ? tid : DBNull.Value });
        _ = await auditCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
