// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using Nx.Infrastructure.Persistence.Identity.Roles;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>PostgreSQL <see cref="IDataSubjectStateReader"/> reading erased flags, last-active-owner state and the legal hold under forced RLS.</summary>
public sealed class PostgresDataSubjectStateReader : IDataSubjectStateReader
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDataSubjectStateReader"/>.</summary>
    public PostgresDataSubjectStateReader(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<DataSubjectSubjectState> GetMemberStateAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool? erased = await ReadFlagAsync(db, DataSubjectSql.GetMemberErased, organizationId.Value, memberId.Value, ct).ConfigureAwait(false);
            if (erased is null)
            {
                return new DataSubjectSubjectState(false, false, false);
            }

            bool lastPermanentOwner = await OwnerGuard.LockOwnersAndCheckLastPermanentAsync(db, organizationId, memberId, nowUtc, ct)
                .ConfigureAwait(false);
            return new DataSubjectSubjectState(true, erased.Value, lastPermanentOwner);
        }
    }

    /// <inheritdoc />
    public async Task<DataSubjectSubjectState> GetContactStateAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool? erased = await ReadFlagAsync(db, DataSubjectSql.GetContactErased, organizationId.Value, contactId, ct).ConfigureAwait(false);
            return erased is null ? new DataSubjectSubjectState(false, false, false) : new DataSubjectSubjectState(true, erased.Value, false);
        }
    }

    /// <inheritdoc />
    public async Task<Guid> GetContactMergeRootAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.GetContactMergeRoot, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(contactId);
            object? value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return value is Guid root ? root : contactId;
        }
    }

    /// <inheritdoc />
    public async Task<DataSubjectSubjectState> GetGroupSenderStateAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(providerUserId);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.GroupSenderExists, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(channelAccountId);
            _ = cmd.Parameters.AddWithValue(providerUserId);
            object? value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return new DataSubjectSubjectState(value is true, false, false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> IsMemberErasedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await ReadFlagAsync(db, DataSubjectSql.GetMemberErased, organizationId.Value, memberId.Value, ct).ConfigureAwait(false) == true;
        }
    }

    /// <inheritdoc />
    public async Task<bool> IsOrganizationOnLegalHoldAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.GetOrganizationLegalHold, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            object? value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return value is true;
        }
    }

    private static async Task<bool?> ReadFlagAsync(OrganizationDbSession db, string sql, Guid organizationId, Guid id, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId);
        _ = cmd.Parameters.AddWithValue(id);
        object? value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return value is bool flag ? flag : null;
    }
}
