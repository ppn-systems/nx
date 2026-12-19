// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// PostgreSQL implementation of <see cref="IOrganizationRoleStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresOrganizationRoleStore : IOrganizationRoleStore
{
    private const int ChunkSize = 500;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOrganizationRoleStore"/>.</summary>
    public PostgresOrganizationRoleStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task EnsureSystemRolesSeededAsync(
        OrganizationId organizationId,
        IReadOnlyList<OrganizationRoleDefinition> systemRoles,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(systemRoles);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            for (int i = 0; i < systemRoles.Count; i++)
            {
                OrganizationRoleDefinition role = systemRoles[i];
                using NpgsqlCommand cmd = new(IdentitySql.EnsureSystemRole, db.Connection, db.Transaction);
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(role.Id.Value);
                _ = cmd.Parameters.AddWithValue(role.Slug);
                _ = cmd.Parameters.AddWithValue(role.DisplayName);
                _ = cmd.Parameters.AddWithValue(role.Priority);
                _ = cmd.Parameters.AddWithValue((short)role.AuthorityTier);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, IdentityDataReaderMapper.ToStringArray(role.Permissions));
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, IdentityDataReaderMapper.ToStringArray(role.Inherits));
                _ = cmd.Parameters.AddWithValue(role.CreatedAt);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(
        OrganizationId organizationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.ListOrganizationRoles);
            _ = first.Parameters.AddWithValue(organizationId.Value);

            List<OrganizationRoleDefinition> roles = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    roles.Add(await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return roles;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberAssignedRole>> ListMemberRoleAssignmentsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.ListMemberRoleAssignments);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);

            List<MemberAssignedRole> assignments = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    OrganizationRoleDefinition role = await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
                    DateTimeOffset? expiresAt = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false);
                    assignments.Add(new MemberAssignedRole(role, expiresAt));
                }
            }

            return assignments;
        }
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
                NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.ListMemberRoleAssignmentsForMembers);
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
    public async Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(
        OrganizationId organizationId,
        IReadOnlyList<RoleId> roleIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleIds);

        if (roleIds.Count == 0)
        {
            return [];
        }

        Guid[] rawIds = new Guid[roleIds.Count];
        for (int i = 0; i < roleIds.Count; i++)
        {
            rawIds[i] = roleIds[i].Value;
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.ListMembersByRoles);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, rawIds);
            _ = first.Parameters.AddWithValue(nowUtc);

            List<MemberId> members = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    members.Add(new MemberId(reader.GetGuid(0)));
                }
            }

            return members;
        }
    }

    /// <inheritdoc />
    public async Task<int> UpdateMemberRoleSummaryAndBumpEpochAsync(
        OrganizationId organizationId,
        MemberId memberId,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.UpdateMemberRoleSummaryAndEpoch);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue((short)summaryRole);
            _ = first.Parameters.AddWithValue((int)summaryCapabilities);
            object? epochObj = await db.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return epochObj is int epoch ? epoch : 1;
        }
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
                NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.UpdateMemberRoleSummariesAndBumpEpoch);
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

    /// <inheritdoc />
    public async Task<OrganizationRoleDefinition> UpsertOrganizationRoleAsync(
        OrganizationId organizationId,
        OrganizationRoleDefinition role,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            OrganizationRoleDefinition saved;
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.UpsertCustomOrganizationRole);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(role.Id.Value);
                _ = first.Parameters.AddWithValue(role.Slug);
                _ = first.Parameters.AddWithValue(role.DisplayName);
                _ = first.Parameters.AddWithValue(role.Priority);
                _ = first.Parameters.AddWithValue((short)role.AuthorityTier);
                _ = first.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, IdentityDataReaderMapper.ToStringArray(role.Permissions));
                _ = first.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, IdentityDataReaderMapper.ToStringArray(role.Inherits));
                _ = first.Parameters.AddWithValue(role.CreatedAt);

                NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        throw new InvalidOperationException($"System role '{role.Slug}' cannot be overwritten.");
                    }

                    saved = await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return saved;
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteCustomOrganizationRoleAsync(
        OrganizationId organizationId,
        string slug,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int affected;
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(IdentitySql.DeleteCustomOrganizationRole);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(slug);
                affected = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (affected == 0)
            {
                return false;
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<SetMemberRolesOutcome> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        bool keepsOwnerRole,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (!keepsOwnerRole)
            {
                // Before any write: serialize with every other owner change and read the committed owner set.
                List<Guid> activeOwners = await OwnerGuard.LockActiveOwnersAsync(db, organizationId, nowUtc, ct).ConfigureAwait(false);
                if (activeOwners.Count == 1 && activeOwners[0] == targetMemberId.Value)
                {
                    return new SetMemberRolesOutcome(MemberMutationStatus.Conflict, 0);
                }
            }

            using (NpgsqlCommand delCmd = new(IdentitySql.DeleteMemberRoles, db.Connection, db.Transaction))
            {
                _ = delCmd.Parameters.AddWithValue(organizationId.Value);
                _ = delCmd.Parameters.AddWithValue(targetMemberId.Value);
                _ = await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            for (int i = 0; i < roleAssignments.Count; i++)
            {
                MemberRoleAssignment assignment = roleAssignments[i];
                using NpgsqlCommand insCmd = new(IdentitySql.InsertMemberRole, db.Connection, db.Transaction);
                _ = insCmd.Parameters.AddWithValue(organizationId.Value);
                _ = insCmd.Parameters.AddWithValue(targetMemberId.Value);
                _ = insCmd.Parameters.AddWithValue(assignment.RoleId.Value);
                _ = insCmd.Parameters.AddWithValue(auditEntry.CreatedAt);
                _ = insCmd.Parameters.AddWithValue((object?)assignment.ExpiresAtUtc ?? DBNull.Value);
                _ = await insCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            int newEpoch;
            using (NpgsqlCommand sumCmd = new(IdentitySql.UpdateMemberRoleSummaryAndEpoch, db.Connection, db.Transaction))
            {
                _ = sumCmd.Parameters.AddWithValue(organizationId.Value);
                _ = sumCmd.Parameters.AddWithValue(targetMemberId.Value);
                _ = sumCmd.Parameters.AddWithValue((short)summaryRole);
                _ = sumCmd.Parameters.AddWithValue((int)summaryCapabilities);
                object? epochObj = await sumCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (epochObj is not int epoch)
                {
                    // Unknown target: the unfinished transaction is rolled back when the session is disposed.
                    return new SetMemberRolesOutcome(MemberMutationStatus.NotFound, 0);
                }

                newEpoch = epoch;
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new SetMemberRolesOutcome(MemberMutationStatus.Applied, newEpoch);
        }
    }
}
