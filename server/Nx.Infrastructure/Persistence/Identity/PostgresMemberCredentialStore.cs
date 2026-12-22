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
    public async Task CreateProvisionedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await InsertMemberRowAsync(db, organizationId, member, ct).ConfigureAwait(false);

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
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task UpdateMemberPasswordAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string newPasswordHash,
        bool mustChangePassword,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPasswordHash);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.UpdateMemberPassword);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(memberId.Value);
                _ = first.Parameters.AddWithValue(newPasswordHash);
                _ = first.Parameters.AddWithValue(mustChangePassword);
                _ = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<MemberRecord?> UpdateMemberProfileAsync(
        OrganizationId organizationId,
        MemberRecord updatedMember,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updatedMember);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(MemberSql.UpdateMemberProfile);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(updatedMember.Id.Value);
            _ = first.Parameters.AddWithValue(updatedMember.DisplayName);
            _ = first.Parameters.AddWithValue(updatedMember.BioDescription);
            _ = first.Parameters.AddWithValue((short)updatedMember.Gender);
            _ = first.Parameters.AddWithValue((short)updatedMember.BirthDay);
            _ = first.Parameters.AddWithValue((short)updatedMember.BirthMonth);
            _ = first.Parameters.AddWithValue(updatedMember.BirthYear);
            _ = first.Parameters.AddWithValue(updatedMember.PhoneNumber);
            _ = first.Parameters.AddWithValue(updatedMember.AvatarObjectId is { } av ? av.Value : DBNull.Value);
            _ = first.Parameters.AddWithValue(updatedMember.CoverObjectId is { } cv ? cv.Value : DBNull.Value);

            MemberRecord? result = null;
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    result = await IdentityDataReaderMapper.ReadMemberAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }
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
