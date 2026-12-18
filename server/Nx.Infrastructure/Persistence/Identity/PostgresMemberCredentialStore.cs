// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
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

            for (int i = 0; i < roleAssignments.Count; i++)
            {
                MemberRoleAssignment assignment = roleAssignments[i];
                using NpgsqlCommand roleCmd = new(IdentitySql.InsertMemberRole, db.Connection, db.Transaction);
                _ = roleCmd.Parameters.AddWithValue(organizationId.Value);
                _ = roleCmd.Parameters.AddWithValue(member.Id.Value);
                _ = roleCmd.Parameters.AddWithValue(assignment.RoleId.Value);
                _ = roleCmd.Parameters.AddWithValue(member.CreatedAt);
                _ = roleCmd.Parameters.AddWithValue((object?)assignment.ExpiresAtUtc ?? DBNull.Value);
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

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand cmd = new(IdentitySql.UpdateMemberPassword, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(newPasswordHash);
                _ = cmd.Parameters.AddWithValue(mustChangePassword);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.UpdateMemberProfile, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(updatedMember.Id.Value);
            _ = cmd.Parameters.AddWithValue(updatedMember.DisplayName);
            _ = cmd.Parameters.AddWithValue(updatedMember.BioDescription);
            _ = cmd.Parameters.AddWithValue((short)updatedMember.Gender);
            _ = cmd.Parameters.AddWithValue((short)updatedMember.BirthDay);
            _ = cmd.Parameters.AddWithValue((short)updatedMember.BirthMonth);
            _ = cmd.Parameters.AddWithValue(updatedMember.BirthYear);
            _ = cmd.Parameters.AddWithValue(updatedMember.PhoneNumber);
            _ = cmd.Parameters.AddWithValue(updatedMember.AvatarObjectId is { } av ? av.Value : DBNull.Value);
            _ = cmd.Parameters.AddWithValue(updatedMember.CoverObjectId is { } cv ? cv.Value : DBNull.Value);

            MemberRecord? result = null;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
        using NpgsqlCommand memberCmd = new(IdentitySql.InsertMember, db.Connection, db.Transaction);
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
