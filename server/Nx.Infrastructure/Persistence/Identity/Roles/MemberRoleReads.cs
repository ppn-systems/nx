// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Domain.Identity.Roles;

namespace Nx.Infrastructure.Persistence.Identity.Roles;

/// <summary>
/// Reads the role assignments of several members and the organization's role catalog, as two commands of a batch the
/// caller owns. Neither takes a lock.
/// </summary>
internal static class MemberRoleReads
{
    /// <summary>Appends the two reads to <paramref name="batch"/>.</summary>
    internal static void AddTo(NpgsqlBatch batch, Guid organizationId, Guid[] memberIds)
    {
        NpgsqlBatchCommand assignments = new(OrganizationRoleSql.ListMemberRoleAssignmentsForMembers);
        _ = assignments.Parameters.AddWithValue(organizationId);
        _ = assignments.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, memberIds);
        batch.BatchCommands.Add(assignments);

        NpgsqlBatchCommand catalog = new(OrganizationRoleSql.ListOrganizationRoles);
        _ = catalog.Parameters.AddWithValue(organizationId);
        batch.BatchCommands.Add(catalog);
    }

    /// <summary>
    /// Reads the two results added by <see cref="AddTo"/>; <paramref name="reader"/> stands at the first of them. A member
    /// without an assignment has no entry.
    /// </summary>
    internal static async Task<(Dictionary<Guid, List<MemberAssignedRole>> ByMember, List<OrganizationRoleDefinition> Catalog)> ReadAsync(
        NpgsqlDataReader reader,
        CancellationToken ct)
    {
        Dictionary<Guid, List<MemberAssignedRole>> byMember = [];
        List<OrganizationRoleDefinition> catalog = [];

        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            OrganizationRoleDefinition role = await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
            DateTimeOffset? expiresAt = await reader.IsDBNullAsync(11, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
            Guid memberId = reader.GetGuid(12);
            if (!byMember.TryGetValue(memberId, out List<MemberAssignedRole>? list))
            {
                list = [];
                byMember[memberId] = list;
            }

            list.Add(new MemberAssignedRole(role, expiresAt));
        }

        _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            catalog.Add(await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false));
        }

        return (byMember, catalog);
    }
}
