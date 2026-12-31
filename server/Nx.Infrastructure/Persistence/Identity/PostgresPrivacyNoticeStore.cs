// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>PostgreSQL <see cref="IPrivacyNoticeStore"/> over the append-only, force-RLS <c>member_privacy_ack</c> table.</summary>
public sealed class PostgresPrivacyNoticeStore : IPrivacyNoticeStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresPrivacyNoticeStore"/>.</summary>
    public PostgresPrivacyNoticeStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<PrivacyAckRecord?> GetLatestAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(PrivacyNoticeSql.GetLatestPrivacyAck, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new PrivacyAckRecord(
                    await reader.GetFieldValueAsync<int>(0, ct).ConfigureAwait(false),
                    await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false));
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> AcknowledgeAsync(
        OrganizationId organizationId,
        MemberId memberId,
        int version,
        DateTimeOffset at,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(PrivacyNoticeSql.InsertPrivacyAck, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue(version);
            _ = cmd.Parameters.AddWithValue(at.UtcDateTime);
            int rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return rows == 1;
        }
    }
}
