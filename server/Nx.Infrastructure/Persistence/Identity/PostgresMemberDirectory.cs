// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence.Chat;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// PostgreSQL implementation of <see cref="IMemberDirectoryReader"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresMemberDirectory : IMemberDirectoryReader
{
    private const int AdminMemberListLimit = 5001;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMemberDirectory"/>.</summary>
    public PostgresMemberDirectory(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<MemberRecord?> FindMemberByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.FindMemberByEmail);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(normalizedEmail);

            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await IdentityDataReaderMapper.ReadMemberAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<MemberRecord?> GetMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.GetMember);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await IdentityDataReaderMapper.ReadMemberAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<MemberId, MemberStatus>> GetMemberStatusesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        if (memberIds.Count == 0)
        {
            return new Dictionary<MemberId, MemberStatus>();
        }

        Guid[] ids = new Guid[memberIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = memberIds[i].Value;
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(ChatSql.GetMemberStatuses);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.Add(new NpgsqlParameter
            {
                Value = ids,
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
            });

            Dictionary<MemberId, MemberStatus> statuses = new(ids.Length);
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    statuses[new MemberId(reader.GetGuid(0))] = (MemberStatus)reader.GetInt16(1);
                }
            }

            return statuses;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberRecord>> ListActiveMembersAsync(
        OrganizationId organizationId,
        int limit = 200,
        CancellationToken ct = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 500);
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.ListActiveMembers);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(clampedLimit);

            List<MemberRecord> members = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    members.Add(await IdentityDataReaderMapper.ReadMemberAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return members;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AdminMemberRow>> ListMembersForAdminAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.ListMembersForAdmin);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(nowUtc);
            _ = first.Parameters.AddWithValue(AdminMemberListLimit);

            List<AdminMemberRow> rows = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await IdentityDataReaderMapper.ReadAdminMemberRowAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return rows;
        }
    }
}
