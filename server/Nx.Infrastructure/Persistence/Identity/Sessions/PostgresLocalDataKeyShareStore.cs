// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Primitives;
using Npgsql;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Identity.Sessions;

/// <summary>PostgreSQL <see cref="ILocalDataKeyShareStore"/> over the force-RLS <c>local_data_key_share</c> table.</summary>
public sealed class PostgresLocalDataKeyShareStore : ILocalDataKeyShareStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresLocalDataKeyShareStore"/>.</summary>
    public PostgresLocalDataKeyShareStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<byte[]?> GetOrCreateAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        byte[] candidate,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand insert = new(LocalDataKeyShareSql.InsertKeyShare, db.Connection, db.Transaction))
            {
                _ = insert.Parameters.AddWithValue(organizationId.Value);
                _ = insert.Parameters.AddWithValue(memberId.Value);
                _ = insert.Parameters.AddWithValue(sessionId.Value);
                _ = insert.Parameters.AddWithValue(nowUtc.UtcDateTime);
                _ = insert.Parameters.AddWithValue(candidate);
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            // A statement of its own, so that it sees the row of a first request that committed while the insert waited.
            byte[]? share;
            using (NpgsqlCommand read = new(LocalDataKeyShareSql.GetKeyShare, db.Connection, db.Transaction))
            {
                _ = read.Parameters.AddWithValue(organizationId.Value);
                _ = read.Parameters.AddWithValue(memberId.Value);
                _ = read.Parameters.AddWithValue(sessionId.Value);
                _ = read.Parameters.AddWithValue(nowUtc.UtcDateTime);
                share = await read.ExecuteScalarAsync(ct).ConfigureAwait(false) as byte[];
            }

            try
            {
                await db.CommitAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                // Nobody gets the array, so it is cleared here.
                if (share is not null)
                {
                    MemorySecurity.ZeroMemory(share);
                }

                throw;
            }

            return share;
        }
    }
}
