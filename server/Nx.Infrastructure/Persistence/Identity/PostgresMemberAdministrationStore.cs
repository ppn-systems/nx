// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// PostgreSQL implementation of <see cref="IMemberAdministrationStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresMemberAdministrationStore : IMemberAdministrationStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMemberAdministrationStore"/>.</summary>
    public PostgresMemberAdministrationStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<MemberMutationOutcome> DisableMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // Lock every active owner first (id order) so two concurrent disables cannot both pass the last-owner guard.
            List<Guid> activeOwners = [];
            using (NpgsqlCommand lockOwners = new(IdentitySql.LockActiveOwners, db.Connection, db.Transaction))
            {
                _ = lockOwners.Parameters.AddWithValue(organizationId.Value);
                _ = lockOwners.Parameters.AddWithValue(SystemRoleCatalog.OwnerSlug);
                _ = lockOwners.Parameters.AddWithValue(nowUtc);
                NpgsqlDataReader reader = await lockOwners.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        activeOwners.Add(reader.GetGuid(0));
                    }
                }
            }

            MemberStatus? current = await ReadLockedStatusAsync(db, organizationId, memberId, ct).ConfigureAwait(false);
            if (current is null)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.NotFound);
            }

            if (current == MemberStatus.Disabled)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.Unchanged);
            }

            if (activeOwners.Count == 1 && activeOwners[0] == memberId.Value)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.Conflict);
            }

            await SetStatusAsync(db, organizationId, memberId, MemberStatus.Disabled, ct).ConfigureAwait(false);
            List<DeviceSessionId> revoked = await DeviceSessionRevocation.RevokeAllSessionsCoreAsync(db, organizationId, memberId, reason, nowUtc, ct)
                .ConfigureAwait(false);
            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new MemberMutationOutcome(MemberMutationStatus.Applied, revoked);
        }
    }

    /// <inheritdoc />
    public async Task<MemberMutationOutcome> EnableMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            MemberStatus? current = await ReadLockedStatusAsync(db, organizationId, memberId, ct).ConfigureAwait(false);
            if (current is null)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.NotFound);
            }

            if (current != MemberStatus.Disabled)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.Unchanged);
            }

            await SetStatusAsync(db, organizationId, memberId, MemberStatus.Active, ct).ConfigureAwait(false);
            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return MemberMutationOutcome.Of(MemberMutationStatus.Applied);
        }
    }

    /// <inheritdoc />
    public async Task<MemberMutationOutcome> UpdateMemberIdentityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string displayName,
        string emailNormalized,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(emailNormalized);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            MemberStatus? current = await ReadLockedStatusAsync(db, organizationId, memberId, ct).ConfigureAwait(false);
            if (current is null)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.NotFound);
            }

            try
            {
                using NpgsqlCommand cmd = new(IdentitySql.UpdateMemberIdentity, db.Connection, db.Transaction);
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(displayName);
                _ = cmd.Parameters.AddWithValue(emailNormalized);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.Conflict);
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return MemberMutationOutcome.Of(MemberMutationStatus.Applied);
        }
    }

    /// <inheritdoc />
    public async Task<MemberMutationOutcome> ResetMemberPasswordAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string newPasswordHash,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPasswordHash);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            MemberStatus? current = await ReadLockedStatusAsync(db, organizationId, memberId, ct).ConfigureAwait(false);
            if (current is null)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.NotFound);
            }

            using (NpgsqlCommand cmd = new(IdentitySql.UpdateMemberPassword, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(newPasswordHash);
                _ = cmd.Parameters.AddWithValue(true);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            List<DeviceSessionId> revoked = await DeviceSessionRevocation.RevokeAllSessionsCoreAsync(db, organizationId, memberId, reason, nowUtc, ct)
                .ConfigureAwait(false);
            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new MemberMutationOutcome(MemberMutationStatus.Applied, revoked);
        }
    }

    private static async Task<MemberStatus?> ReadLockedStatusAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(IdentitySql.LockMemberStatus, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? (MemberStatus)(byte)reader.GetInt16(0)
                : null;
        }
    }

    private static async Task SetStatusAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        MemberStatus status,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(IdentitySql.SetMemberStatus, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);
        _ = cmd.Parameters.AddWithValue((short)status);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
