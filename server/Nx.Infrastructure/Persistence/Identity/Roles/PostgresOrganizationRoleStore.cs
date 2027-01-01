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
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity.Roles;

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

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // A sync of stale system grants changes what summaries are computed from.
            _ = await LockPermissionWritesFirstAsync(db, organizationId, decidedOn: null, ct).ConfigureAwait(false);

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

            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            return await CompletePermissionInputsAsync(db, organizationId, reader, ct).ConfigureAwait(false);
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
    public async Task<RoleUpsertOutcome> UpsertOrganizationRoleAsync(
        OrganizationId organizationId,
        OrganizationRoleDefinition role,
        AuditLogEntry auditEntry,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (!await LockPermissionWritesFirstAsync(db, organizationId, decidedOn, ct).ConfigureAwait(false))
            {
                return new RoleUpsertOutcome(CatalogChanged: true, Saved: null);
            }

            OrganizationRoleDefinition saved;
            bool creating = role.Revision == 0;
            using (NpgsqlCommand write = new(
                creating ? OrganizationRoleSql.InsertCustomOrganizationRole : OrganizationRoleSql.UpdateCustomOrganizationRole,
                db.Connection,
                db.Transaction))
            {
                _ = write.Parameters.AddWithValue(organizationId.Value);
                if (creating)
                {
                    _ = write.Parameters.AddWithValue(role.Id.Value);
                }

                _ = write.Parameters.AddWithValue(role.Slug);
                _ = write.Parameters.AddWithValue(role.DisplayName);
                _ = write.Parameters.AddWithValue(role.Priority);
                _ = write.Parameters.AddWithValue((short)role.AuthorityTier);
                _ = write.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, IdentityDataReaderMapper.ToStringArray(role.Permissions));
                _ = write.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, IdentityDataReaderMapper.ToStringArray(role.Inherits));
                if (creating)
                {
                    _ = write.Parameters.AddWithValue(role.CreatedAt);
                }
                else
                {
                    _ = write.Parameters.AddWithValue(role.Revision);
                }

                NpgsqlDataReader reader = await write.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new RoleUpsertOutcome(CatalogChanged: false, Saved: null);
                    }

                    saved = await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new RoleUpsertOutcome(CatalogChanged: false, saved);
        }
    }

    /// <inheritdoc />
    public async Task<RoleDeleteOutcome> DeleteCustomOrganizationRoleAsync(
        OrganizationId organizationId,
        RoleId roleId,
        string slug,
        long revision,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (!await LockPermissionWritesFirstAsync(db, organizationId, decidedOn, ct).ConfigureAwait(false))
            {
                return new RoleDeleteOutcome(CatalogChanged: true, Holders: null);
            }

            // Read before the delete removes the assignments.
            List<MemberId> holders = [];
            using (NpgsqlCommand list = new(OrganizationRoleSql.ListMembersByRoles, db.Connection, db.Transaction))
            {
                _ = list.Parameters.AddWithValue(organizationId.Value);
                _ = list.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, new[] { roleId.Value });
                _ = list.Parameters.AddWithValue(nowUtc);
                NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        holders.Add(new MemberId(reader.GetGuid(0)));
                    }
                }
            }

            using (NpgsqlCommand delete = new(OrganizationRoleSql.DeleteCustomOrganizationRole, db.Connection, db.Transaction))
            {
                _ = delete.Parameters.AddWithValue(organizationId.Value);
                _ = delete.Parameters.AddWithValue(slug);
                _ = delete.Parameters.AddWithValue(revision);
                if (await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 0)
                {
                    return new RoleDeleteOutcome(CatalogChanged: false, Holders: null);
                }
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new RoleDeleteOutcome(CatalogChanged: false, holders);
        }
    }

    /// <inheritdoc />
    public async Task<SetMemberRolesOutcome> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        bool keepsPermanentOwnerRole,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        IReadOnlyList<MemberRoleGrant>? basedOn,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // One round trip. The later statements take their own snapshots, after the lock was granted.
            (RoleCatalogStamp committed, List<MemberRoleGrant> stored) =
                await LockAndReadGrantsAsync(db, organizationId, targetMemberId, ct).ConfigureAwait(false);
            if (basedOn is not null && !MemberRoleGrant.HoldSameLiveGrants(stored, basedOn, nowUtc))
            {
                return new SetMemberRolesOutcome(MemberMutationStatus.Stale, 0);
            }

            if (decidedOn is { } expected && expected != committed)
            {
                return new SetMemberRolesOutcome(MemberMutationStatus.CatalogChanged, 0);
            }

            // Before any write: serialize with every other owner change and read the committed owner set.
            if (!keepsPermanentOwnerRole
                && await OwnerGuard.LockOwnersAndCheckLastPermanentAsync(db, organizationId, targetMemberId, nowUtc, ct).ConfigureAwait(false))
            {
                return new SetMemberRolesOutcome(MemberMutationStatus.Conflict, 0);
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

            // Computed here, not by the caller: the catalog the caller read may have changed before the lock was granted.
            MemberPermissionInputs inputs = await ReadPermissionInputsAsync(db, organizationId, targetMemberId, ct).ConfigureAwait(false);
            EffectivePermissionSet effective = EffectivePermissionSet.FromAssignedRoles(inputs.Assignments, inputs.Catalog, nowUtc);

            int newEpoch;
            using (NpgsqlCommand sumCmd = new(OrganizationRoleSql.UpdateMemberRoleSummariesAndBumpEpoch, db.Connection, db.Transaction))
            {
                _ = sumCmd.Parameters.AddWithValue(organizationId.Value);
                _ = sumCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, new[] { targetMemberId.Value });
                _ = sumCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Smallint, new[] { (short)effective.ToSummaryRole() });
                _ = sumCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Integer, new[] { (int)effective.ToSummaryCapabilities() });
                NpgsqlDataReader reader = await sumCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        // Unknown target: the unfinished transaction is rolled back when the session is disposed.
                        return new SetMemberRolesOutcome(MemberMutationStatus.NotFound, 0);
                    }

                    newEpoch = reader.GetInt32(1);
                }
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new SetMemberRolesOutcome(MemberMutationStatus.Applied, newEpoch, effective);
        }
    }

    private static async Task<(RoleCatalogStamp Stamp, List<MemberRoleGrant> Grants)> LockAndReadGrantsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
    {
        NpgsqlBatch batch = new(db.Connection, db.Transaction);
        await using (batch.ConfigureAwait(false))
        {
            NpgsqlBatchCommand lockCmd = new(OrganizationRoleSql.LockPermissionWrites);
            _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
            batch.BatchCommands.Add(lockCmd);

            NpgsqlBatchCommand stampCmd = new(OrganizationRoleSql.ReadRoleCatalogStamp);
            _ = stampCmd.Parameters.AddWithValue(organizationId.Value);
            batch.BatchCommands.Add(stampCmd);

            NpgsqlBatchCommand assignmentsCmd = new(OrganizationRoleSql.ListMemberRoleAssignments);
            _ = assignmentsCmd.Parameters.AddWithValue(organizationId.Value);
            _ = assignmentsCmd.Parameters.AddWithValue(memberId.Value);
            batch.BatchCommands.Add(assignmentsCmd);

            List<MemberRoleGrant> grants = [];
            NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                RoleCatalogStamp stamp = await ReadStampAsync(reader, ct).ConfigureAwait(false);
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    DateTimeOffset? expiresAt = await reader.IsDBNullAsync(11, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
                    grants.Add(new MemberRoleGrant(reader.GetString(2), expiresAt));
                }

                return (stamp, grants);
            }
        }
    }

    private static async Task<RoleCatalogStamp> ReadStampAsync(NpgsqlDataReader reader, CancellationToken ct)
        => await reader.ReadAsync(ct).ConfigureAwait(false)
            ? new RoleCatalogStamp(reader.GetInt32(0), reader.GetInt64(1))
            : throw new InvalidOperationException("The role catalog stamp query returned no row.");

    // The lock as the first command of a deferred session, and in the same round trip the comparison of the catalog with
    // the one the caller decided on. False: another catalog, so the caller writes nothing.
    internal static async Task<bool> LockPermissionWritesFirstAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct)
    {
        NpgsqlBatchCommand first = db.CreateFirstCommand(OrganizationRoleSql.LockPermissionWrites);
        _ = first.Parameters.AddWithValue(organizationId.Value);
        if (decidedOn is null)
        {
            _ = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            return true;
        }

        NpgsqlBatchCommand stampCmd = db.AddToFirstBatch(OrganizationRoleSql.ReadRoleCatalogStamp);
        _ = stampCmd.Parameters.AddWithValue(organizationId.Value);
        NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
            return await ReadStampAsync(reader, ct).ConfigureAwait(false) == decidedOn;
        }
    }

    private static async Task<MemberPermissionInputs> ReadPermissionInputsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OrganizationRoleSql.ListMemberRoleAssignments, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await CompletePermissionInputsAsync(db, organizationId, reader, ct).ConfigureAwait(false);
    }

    internal static async Task<List<OrganizationRoleDefinition>> ReadCatalogAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        CancellationToken ct)
    {
        List<OrganizationRoleDefinition> catalog = [];
        using NpgsqlCommand cmd = new(OrganizationRoleSql.ListOrganizationRoles, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                catalog.Add(await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false));
            }
        }

        return catalog;
    }

    // Takes ownership of the assignments reader; reads the catalog only when there is at least one assignment.
    private static async Task<MemberPermissionInputs> CompletePermissionInputsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        NpgsqlDataReader assignmentsReader,
        CancellationToken ct)
    {
        List<MemberAssignedRole> assignments = [];
        await using (assignmentsReader.ConfigureAwait(false))
        {
            while (await assignmentsReader.ReadAsync(ct).ConfigureAwait(false))
            {
                OrganizationRoleDefinition role = await IdentityDataReaderMapper.ReadRoleDefinitionAsync(assignmentsReader, ct).ConfigureAwait(false);
                DateTimeOffset? expiresAt = await assignmentsReader.IsDBNullAsync(11, ct).ConfigureAwait(false)
                    ? null
                    : await assignmentsReader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
                assignments.Add(new MemberAssignedRole(role, expiresAt));
            }
        }

        List<OrganizationRoleDefinition> catalog = assignments.Count > 0
            ? await ReadCatalogAsync(db, organizationId, ct).ConfigureAwait(false)
            : [];

        return new MemberPermissionInputs { Assignments = assignments, Catalog = catalog };
    }
}
