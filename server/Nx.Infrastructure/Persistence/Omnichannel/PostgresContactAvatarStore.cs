// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IContactAvatarStore"/> for contact avatars, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresContactAvatarStore : IContactAvatarStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresContactAvatarStore"/>.</summary>
    public PostgresContactAvatarStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<ContactAvatarState?> GetContactAvatarStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(providerUserId);

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ContactAvatarSql.GetContactAvatarState);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);
            Add(first, providerUserId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                string? hash = await reader.IsDBNullAsync(1, ct).ConfigureAwait(false) ? null : reader.GetString(1);
                return new ContactAvatarState(reader.GetGuid(0), hash);
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> SetContactAvatarAsync(
        OrganizationId organizationId,
        Guid contactId,
        Guid objectId,
        string sourceHash,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceHash);

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ContactAvatarSql.SetContactAvatar);
            Add(first, organizationId.Value);
            Add(first, contactId);
            Add(first, objectId);
            Add(first, sourceHash);

            bool updated = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) is not null;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated;
        }
    }
    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
