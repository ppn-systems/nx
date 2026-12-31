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
using Nx.Domain.Identity.Members;

namespace Nx.Infrastructure.Persistence.Identity.Members;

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
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.FindMemberByEmail);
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
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.GetMember);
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
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.GetMemberStatuses);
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
    public async Task<IReadOnlyDictionary<MemberId, StorageObjectId>> GetMemberPicturesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        if (memberIds.Count == 0)
        {
            return new Dictionary<MemberId, StorageObjectId>();
        }

        Guid[] ids = new Guid[memberIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = memberIds[i].Value;
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.GetMemberPictures);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.Add(new NpgsqlParameter
            {
                Value = ids,
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
            });

            Dictionary<MemberId, StorageObjectId> pictures = new(ids.Length);
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    pictures[new MemberId(reader.GetGuid(0))] = new StorageObjectId(reader.GetGuid(1));
                }
            }

            return pictures;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberSearchRow>> SearchActiveMembersAsync(
        OrganizationId organizationId,
        string text,
        MemberSearchCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);

        int clampedLimit = Math.Clamp(limit, 1, 500);
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.SearchActiveMembers);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(text);
            _ = first.Parameters.Add(new NpgsqlParameter
            {
                Value = after is { } name ? name.SortName : DBNull.Value,
                NpgsqlDbType = NpgsqlDbType.Text,
            });
            _ = first.Parameters.Add(new NpgsqlParameter
            {
                Value = after is { } id ? id.MemberId.Value : DBNull.Value,
                NpgsqlDbType = NpgsqlDbType.Uuid,
            });
            _ = first.Parameters.AddWithValue(clampedLimit);

            List<MemberSearchRow> rows = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    MemberRecord member = await IdentityDataReaderMapper.ReadMemberAsync(reader, ct).ConfigureAwait(false);
                    rows.Add(new MemberSearchRow(member, reader.GetString(reader.GetOrdinal("name_search"))));
                }
            }

            return rows;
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
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.ListMembersForAdmin);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(nowUtc);
            _ = first.Parameters.AddWithValue(AdminMemberListLimit);
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = DBNull.Value });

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
