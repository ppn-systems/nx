// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// PostgreSQL implementation of <see cref="IOrganizationRoleStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresOrganizationRoleStore : IOrganizationRoleStore
{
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

        if (systemRoles.Count == 0)
        {
            return;
        }

        int count = systemRoles.Count;
        Guid[] ids = new Guid[count];
        string[] slugs = new string[count];
        string[] displayNames = new string[count];
        short[] priorities = new short[count];
        short[] tiers = new short[count];
        string[] permissions = new string[count];
        string[] inherits = new string[count];
        DateTimeOffset[] createdAts = new DateTimeOffset[count];
        for (int i = 0; i < count; i++)
        {
            OrganizationRoleDefinition role = systemRoles[i];
            ids[i] = role.Id.Value;
            slugs[i] = role.Slug;
            displayNames[i] = role.DisplayName;
            priorities[i] = role.Priority;
            tiers[i] = (short)role.AuthorityTier;
            permissions[i] = JoinNewlineDelimited(role.Permissions);
            inherits[i] = JoinNewlineDelimited(role.Inherits);
            createdAts[i] = role.CreatedAt;
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<Guid> changedRoleIds = [];
            using (NpgsqlCommand cmd = new(OrganizationRoleSql.EnsureSystemRoles, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Uuid, organizationId.Value);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, ids);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, slugs);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, displayNames);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Smallint, priorities);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Smallint, tiers);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, permissions);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, inherits);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, createdAts);
                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        if (reader.GetBoolean(1))
                        {
                            changedRoleIds.Add(reader.GetGuid(0));
                        }
                    }
                }
            }

            if (changedRoleIds.Count > 0)
            {
                // Stored system-role grants were stale and have just been synced to the catalog: invalidate holders' permission epoch (by the stored ids).
                using NpgsqlCommand bump = new(OrganizationRoleSql.BumpEpochForRolesHolders, db.Connection, db.Transaction);
                _ = bump.Parameters.AddWithValue(NpgsqlDbType.Uuid, organizationId.Value);
                _ = bump.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, changedRoleIds.ToArray());
                _ = await bump.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Joins permission nodes or slugs with a newline for the set-based seed; fails closed when a node is empty or contains a line break
    /// (a break would split into extra grants and a lone empty node would not round-trip through <c>string_to_array</c>).
    /// </summary>
    internal static string JoinNewlineDelimited(IReadOnlyList<string> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            string item = items[i];
            if (string.IsNullOrWhiteSpace(item)
                || item.Contains('\n', StringComparison.Ordinal)
                || item.Contains('\r', StringComparison.Ordinal))
            {
                throw new InvalidOperationException("System role permission or inherit entries must not be empty or contain line breaks.");
            }
        }

        return string.Join('\n', items);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(
        OrganizationId organizationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.ListOrganizationRoles);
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
            NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.ListMemberRoleAssignments);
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
    public async Task<MemberPermissionInputs> LoadMemberPermissionInputsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.ListMemberRoleAssignments);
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

            List<OrganizationRoleDefinition> catalog = [];
            if (assignments.Count > 0)
            {
                using NpgsqlCommand catalogCmd = new(OrganizationRoleSql.ListOrganizationRoles, db.Connection, db.Transaction);
                _ = catalogCmd.Parameters.AddWithValue(organizationId.Value);
                NpgsqlDataReader catalogReader = await catalogCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (catalogReader.ConfigureAwait(false))
                {
                    while (await catalogReader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        catalog.Add(await IdentityDataReaderMapper.ReadRoleDefinitionAsync(catalogReader, ct).ConfigureAwait(false));
                    }
                }
            }

            return new MemberPermissionInputs { Assignments = assignments, Catalog = catalog };
        }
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
            NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.ListMembersByRoles);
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
            NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.UpdateMemberRoleSummaryAndEpoch);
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
                NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.UpsertCustomOrganizationRole);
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
                NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.DeleteCustomOrganizationRole);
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

            using (NpgsqlCommand delCmd = new(OrganizationRoleSql.DeleteMemberRoles, db.Connection, db.Transaction))
            {
                _ = delCmd.Parameters.AddWithValue(organizationId.Value);
                _ = delCmd.Parameters.AddWithValue(targetMemberId.Value);
                _ = await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (roleAssignments.Count > 0)
            {
                Guid[] roleIds = new Guid[roleAssignments.Count];
                DateTimeOffset?[] expiries = new DateTimeOffset?[roleAssignments.Count];
                for (int i = 0; i < roleAssignments.Count; i++)
                {
                    roleIds[i] = roleAssignments[i].RoleId.Value;
                    expiries[i] = roleAssignments[i].ExpiresAtUtc;
                }

                using NpgsqlCommand insCmd = new(OrganizationRoleSql.InsertMemberRoles, db.Connection, db.Transaction);
                _ = insCmd.Parameters.AddWithValue(NpgsqlDbType.Uuid, organizationId.Value);
                _ = insCmd.Parameters.AddWithValue(NpgsqlDbType.Uuid, targetMemberId.Value);
                _ = insCmd.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, auditEntry.CreatedAt);
                _ = insCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, roleIds);
                _ = insCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, expiries);
                _ = await insCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            int newEpoch;
            using (NpgsqlCommand sumCmd = new(OrganizationRoleSql.UpdateMemberRoleSummaryAndEpoch, db.Connection, db.Transaction))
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
