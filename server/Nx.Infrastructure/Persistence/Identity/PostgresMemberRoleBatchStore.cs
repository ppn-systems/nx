// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// PostgreSQL implementation of <see cref="IMemberRoleBatchStore"/>: batched, organization-scoped reads and writes
/// through <see cref="OrganizationDbSession"/> (forced row level security), chunked at 500 members per statement.
/// </summary>
public sealed class PostgresMemberRoleBatchStore : IMemberRoleBatchStore
{
    private const int ChunkSize = 500;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMemberRoleBatchStore"/>.</summary>
    public PostgresMemberRoleBatchStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(MemberId MemberId, MemberAssignedRole Assignment)>> ListMemberRoleAssignmentsForMembersAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        if (memberIds.Count == 0)
        {
            return [];
        }

        List<(MemberId MemberId, MemberAssignedRole Assignment)> result = [];
        for (int offset = 0; offset < memberIds.Count; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, memberIds.Count - offset);
            Guid[] rawIds = new Guid[count];
            for (int i = 0; i < count; i++)
            {
                rawIds[i] = memberIds[offset + i].Value;
            }

            OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.ListMemberRoleAssignmentsForMembers);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, rawIds);

                NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        OrganizationRoleDefinition role = await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
                        DateTimeOffset? expiresAt = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                            ? null
                            : await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false);
                        result.Add((new MemberId(reader.GetGuid(11)), new MemberAssignedRole(role, expiresAt)));
                    }
                }
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(MemberId MemberId, int PermissionEpoch)>> UpdateMemberRoleSummariesAndBumpEpochAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberRoleSummaryUpdate> updates,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updates);

        if (updates.Count == 0)
        {
            return [];
        }

        List<(MemberId MemberId, int PermissionEpoch)> result = new(updates.Count);
        for (int offset = 0; offset < updates.Count; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, updates.Count - offset);
            Guid[] ids = new Guid[count];
            short[] roles = new short[count];
            int[] capabilities = new int[count];
            for (int i = 0; i < count; i++)
            {
                MemberRoleSummaryUpdate update = updates[offset + i];
                ids[i] = update.MemberId.Value;
                roles[i] = (short)update.SummaryRole;
                capabilities[i] = (int)update.SummaryCapabilities;
            }

            OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.UpdateMemberRoleSummariesAndBumpEpoch);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, ids);
                _ = first.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Smallint, roles);
                _ = first.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Integer, capabilities);

                NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        result.Add((new MemberId(reader.GetGuid(0)), reader.GetInt32(1)));
                    }
                }

                await db.CommitAsync(ct).ConfigureAwait(false);
            }
        }

        return result;
    }
}
