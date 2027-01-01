// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Roles;

namespace Nx.Infrastructure.Persistence.Identity.Members;

/// <summary>
/// PostgreSQL implementation of <see cref="IMemberCredentialStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresMemberCredentialStore : IMemberCredentialStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMemberCredentialStore"/>.</summary>
    public PostgresMemberCredentialStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task CreateProvisionedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
        => this.CreateMemberAsync(organizationId, member, roleAssignments, auditEntry, onlyFirst: false, decidedOn: null, ct);

    /// <inheritdoc />
    public async Task<OpStatus> TryCreateMemberWithDecidedRolesAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        RoleCatalogStamp decidedOn,
        CancellationToken ct = default)
    {
        try
        {
            return await this.CreateMemberAsync(organizationId, member, roleAssignments, auditEntry, onlyFirst: false, decidedOn, ct).ConfigureAwait(false)
                ? OpStatus.Ok
                : OpStatus.Stale;
        }
        catch (PostgresException ex) when (IsTakenEmail(ex))
        {
            // Two at once passed the service's look: the second is told what the first would have been.
            return OpStatus.Conflict;
        }
    }

    /// <inheritdoc />
    public Task<bool> TryCreateFirstMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
        => this.CreateMemberAsync(organizationId, member, roleAssignments, auditEntry, onlyFirst: true, decidedOn: null, ct);

    /// <inheritdoc />
    public async Task<bool> HasAnyMemberAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.HasAnyMember);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            return await db.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) is true;
        }
    }

    private async Task<bool> CreateMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        bool onlyFirst,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // A role delete lists its holders under this lock, so it cannot miss a member being provisioned with that role.
            if (!await PostgresOrganizationRoleStore.LockPermissionWritesFirstAsync(db, organizationId, decidedOn, ct).ConfigureAwait(false))
            {
                return false;
            }

            // Under the lock, a statement of its own sees every member committed before the lock was granted.
            if (onlyFirst && await HasMemberRowAsync(db, organizationId, ct).ConfigureAwait(false))
            {
                return false;
            }

            await InsertMemberAsync(db, organizationId, member, roleAssignments, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    internal static bool IsTakenEmail(PostgresException ex)
        => ex.SqlState == PostgresErrorCodes.UniqueViolation
            && ex.TableName == "member"
            && ex.ConstraintName?.EndsWith("_email", StringComparison.Ordinal) == true;

    /// <summary>
    /// Inserts a member with its roles and audit row in the caller's transaction, which holds the permission lock.
    /// </summary>
    internal static async Task InsertMemberAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct)
    {
        // The caller computed the summary before this transaction; a role may have changed since.
        MemberRecord stored = roleAssignments.Count == 0
            ? member
            : await WithCommittedSummaryAsync(db, organizationId, member, roleAssignments, ct).ConfigureAwait(false);
        await InsertMemberRowAsync(db, organizationId, stored, ct).ConfigureAwait(false);

        if (roleAssignments.Count > 0)
        {
            Guid[] roleIds = new Guid[roleAssignments.Count];
            DateTimeOffset?[] expiries = new DateTimeOffset?[roleAssignments.Count];
            for (int i = 0; i < roleAssignments.Count; i++)
            {
                roleIds[i] = roleAssignments[i].RoleId.Value;
                expiries[i] = roleAssignments[i].ExpiresAtUtc;
            }

            using NpgsqlCommand roleCmd = new(OrganizationRoleSql.InsertMemberRoles, db.Connection, db.Transaction);
            _ = roleCmd.Parameters.AddWithValue(NpgsqlDbType.Uuid, organizationId.Value);
            _ = roleCmd.Parameters.AddWithValue(NpgsqlDbType.Uuid, member.Id.Value);
            _ = roleCmd.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, member.CreatedAt);
            _ = roleCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, roleIds);
            _ = roleCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, expiries);
            _ = await roleCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, MemberRecord? Member)> UpdateMemberProfileAsync(
        OrganizationId organizationId,
        MemberRecord updatedMember,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updatedMember);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            Guid? avatar;
            Guid? cover;
            using (NpgsqlCommand read = new(MemberSql.LockMemberPictures, db.Connection, db.Transaction))
            {
                _ = read.Parameters.AddWithValue(organizationId.Value);
                _ = read.Parameters.AddWithValue(updatedMember.Id.Value);
                NpgsqlDataReader current = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (current.ConfigureAwait(false))
                {
                    if (!await current.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return (OpStatus.NotFound, null);
                    }

                    avatar = await current.ReadNullableGuidAsync(0, ct).ConfigureAwait(false);
                    cover = await current.ReadNullableGuidAsync(1, ct).ConfigureAwait(false);
                }
            }

            if (!await TryLockNewPictureAsync(db, organizationId, updatedMember.AvatarObjectId, avatar, StorageObjectPurpose.UserAvatar, ct).ConfigureAwait(false)
                || !await TryLockNewPictureAsync(db, organizationId, updatedMember.CoverObjectId, cover, StorageObjectPurpose.UserCover, ct).ConfigureAwait(false))
            {
                return (OpStatus.Invalid, null);
            }

            using NpgsqlCommand update = new(MemberSql.UpdateMemberProfile, db.Connection, db.Transaction);
            _ = update.Parameters.AddWithValue(organizationId.Value);
            _ = update.Parameters.AddWithValue(updatedMember.Id.Value);
            _ = update.Parameters.AddWithValue(updatedMember.DisplayName);
            _ = update.Parameters.AddWithValue(updatedMember.BioDescription);
            _ = update.Parameters.AddWithValue((short)updatedMember.Gender);
            _ = update.Parameters.AddWithValue((short)updatedMember.BirthDay);
            _ = update.Parameters.AddWithValue((short)updatedMember.BirthMonth);
            _ = update.Parameters.AddWithValue(updatedMember.BirthYear);
            _ = update.Parameters.AddWithValue(updatedMember.PhoneNumber);
            _ = update.Parameters.AddWithValue(updatedMember.AvatarObjectId is { } av ? av.Value : DBNull.Value);
            _ = update.Parameters.AddWithValue(updatedMember.CoverObjectId is { } cv ? cv.Value : DBNull.Value);

            MemberRecord? result = null;
            NpgsqlDataReader reader = await update.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    result = await IdentityDataReaderMapper.ReadMemberAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return result is null ? (OpStatus.NotFound, null) : (OpStatus.Ok, result);
        }
    }

    /// <summary>An id that stays or is removed needs no lock; a new one must still be a committed object of the purpose.</summary>
    private static async Task<bool> TryLockNewPictureAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        StorageObjectId? chosen,
        Guid? current,
        StorageObjectPurpose purpose,
        CancellationToken ct)
    {
        if (chosen is not { } id || id.Value == current)
        {
            return true;
        }

        using NpgsqlCommand check = new(MemberSql.LockCommittedMemberPicture, db.Connection, db.Transaction);
        _ = check.Parameters.AddWithValue(organizationId.Value);
        _ = check.Parameters.AddWithValue(id.Value);
        _ = check.Parameters.AddWithValue((short)purpose);
        return await check.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private static async Task<bool> HasMemberRowAsync(OrganizationDbSession db, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(MemberSql.HasAnyMember, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
    }

    private static async Task<MemberRecord> WithCommittedSummaryAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        CancellationToken ct)
    {
        List<OrganizationRoleDefinition> catalog = await PostgresOrganizationRoleStore.ReadCatalogAsync(db, organizationId, ct).ConfigureAwait(false);
        List<MemberAssignedRole> assigned =
        [
            .. roleAssignments.Join(catalog, static a => a.RoleId, static r => r.Id, static (a, r) => new MemberAssignedRole(r, a.ExpiresAtUtc)),
        ];
        EffectivePermissionSet effective = EffectivePermissionSet.FromAssignedRoles(assigned, catalog, member.CreatedAt);
        return member with { Role = effective.ToSummaryRole(), Capabilities = effective.ToSummaryCapabilities() };
    }

    private static async Task InsertMemberRowAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberRecord member,
        CancellationToken ct)
    {
        using NpgsqlCommand memberCmd = new(MemberSql.InsertMember, db.Connection, db.Transaction);
        _ = memberCmd.Parameters.AddWithValue(organizationId.Value);
        _ = memberCmd.Parameters.AddWithValue(member.Id.Value);
        _ = memberCmd.Parameters.AddWithValue(member.DisplayName);
        _ = memberCmd.Parameters.AddWithValue((object?)member.EmailNormalized ?? DBNull.Value);
        _ = memberCmd.Parameters.AddWithValue((object?)member.PasswordHash ?? DBNull.Value);
        _ = memberCmd.Parameters.AddWithValue(member.MustChangePassword);
        _ = memberCmd.Parameters.AddWithValue(member.PermissionEpoch);
        _ = memberCmd.Parameters.AddWithValue((short)member.Role);
        _ = memberCmd.Parameters.AddWithValue((int)member.Capabilities);
        _ = memberCmd.Parameters.AddWithValue((short)member.Status);
        _ = memberCmd.Parameters.AddWithValue(member.CreatedAt);
        _ = await memberCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
