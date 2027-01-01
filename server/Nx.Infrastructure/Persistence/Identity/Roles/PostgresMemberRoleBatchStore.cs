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
using Nx.Domain.Identity.Roles;

namespace Nx.Infrastructure.Persistence.Identity.Roles;

/// <summary>
/// PostgreSQL implementation of <see cref="IMemberRoleBatchStore"/>: batched, organization-scoped refresh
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
    public async Task<IReadOnlyList<MemberPermissionRefresh>> RefreshMemberRoleSummariesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        bool keepSummaryWithoutAssignments,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        List<MemberPermissionRefresh> result = new(memberIds.Count);
        for (int offset = 0; offset < memberIds.Count; offset += ChunkSize)
        {
            Guid[] ids = new Guid[Math.Min(ChunkSize, memberIds.Count - offset)];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = memberIds[offset + i].Value;
            }

            await this.RefreshChunkAsync(organizationId, ids, keepSummaryWithoutAssignments, nowUtc, result, ct).ConfigureAwait(false);
        }

        return result;
    }

    // One transaction per chunk, so the lock is held for a bounded time.
    private async Task RefreshChunkAsync(
        OrganizationId organizationId,
        Guid[] ids,
        bool keepSummaryWithoutAssignments,
        DateTimeOffset nowUtc,
        List<MemberPermissionRefresh> result,
        CancellationToken ct)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            Dictionary<Guid, List<MemberAssignedRole>> byMember;
            List<OrganizationRoleDefinition> catalog;

            // Each statement of the batch takes its own snapshot, so the reads see what was committed when the lock was granted.
            NpgsqlBatch batch = new(db.Connection, db.Transaction);
            await using (batch.ConfigureAwait(false))
            {
                NpgsqlBatchCommand lockCmd = new(OrganizationRoleSql.LockPermissionWrites);
                _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
                batch.BatchCommands.Add(lockCmd);
                MemberRoleReads.AddTo(batch, organizationId.Value, ids);

                NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    (byMember, catalog) = await MemberRoleReads.ReadAsync(reader, ct).ConfigureAwait(false);
                }
            }

            Dictionary<string, CompiledRole> compiled = RoleHierarchyCompiler.CompileCatalog(catalog);
            EffectivePermissionSet?[] sets = new EffectivePermissionSet?[ids.Length];
            short?[] roles = new short?[ids.Length];
            int?[] capabilities = new int?[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                EffectivePermissionSet? next = byMember.TryGetValue(ids[i], out List<MemberAssignedRole>? assignments)
                    ? EffectivePermissionSet.FromAssignedRoles(assignments, compiled, nowUtc)
                    : keepSummaryWithoutAssignments ? null : EffectivePermissionSet.Empty;
                sets[i] = next;
                roles[i] = next is null ? null : (short)next.ToSummaryRole();
                capabilities[i] = next is null ? null : (int)next.ToSummaryCapabilities();
            }

            Dictionary<Guid, int> epochs = new(ids.Length);
            using (NpgsqlCommand update = new(OrganizationRoleSql.UpdateMemberRoleSummariesAndBumpEpoch, db.Connection, db.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, ids);
                _ = update.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Smallint, roles);
                _ = update.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Integer, capabilities);

                NpgsqlDataReader reader = await update.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        epochs[reader.GetGuid(0)] = reader.GetInt32(1);
                    }
                }
            }

            await db.CommitAsync(ct).ConfigureAwait(false);

            for (int i = 0; i < ids.Length; i++)
            {
                if (epochs.TryGetValue(ids[i], out int epoch))
                {
                    result.Add(new MemberPermissionRefresh(new MemberId(ids[i]), sets[i], epoch));
                }
            }
        }
    }
}
