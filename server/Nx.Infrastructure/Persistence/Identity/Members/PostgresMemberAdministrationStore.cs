// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.Sessions;

namespace Nx.Infrastructure.Persistence.Identity.Members;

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
            // Lock every active owner first (id order) so concurrent disables/demotions cannot both pass the last-owner guard.
            bool lastPermanentOwner = await OwnerGuard.LockOwnersAndCheckLastPermanentAsync(db, organizationId, memberId, nowUtc, ct)
                .ConfigureAwait(false);

            MemberStatus? current = await ReadLockedStatusAsync(db, organizationId, memberId, ct).ConfigureAwait(false);
            if (current is null)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.NotFound);
            }

            if (current == MemberStatus.Disabled)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.Unchanged);
            }

            if (lastPermanentOwner)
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
        string? displayName,
        string? emailNormalized,
        Func<bool, bool, AuditLogEntry> auditFor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditFor);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            string storedName;
            string storedEmail;
            {
                using NpgsqlCommand read = new(MemberSql.LockMemberIdentity, db.Connection, db.Transaction);
                _ = read.Parameters.AddWithValue(organizationId.Value);
                _ = read.Parameters.AddWithValue(memberId.Value);
                NpgsqlDataReader reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return MemberMutationOutcome.Of(MemberMutationStatus.NotFound);
                    }

                    storedName = reader.GetString(0);
                    // An erased member keeps no email.
                    storedEmail = await reader.IsDBNullAsync(1, ct).ConfigureAwait(false) ? string.Empty : reader.GetString(1);
                }
            }

            bool nameChanges = displayName is not null && !string.Equals(storedName, displayName, StringComparison.Ordinal);
            bool emailChanges = emailNormalized is not null && !string.Equals(storedEmail, emailNormalized, StringComparison.Ordinal);
            if (!nameChanges && !emailChanges)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.Unchanged);
            }

            try
            {
                if (nameChanges)
                {
                    await WriteColumnAsync(db, MemberSql.UpdateMemberDisplayName, organizationId, memberId, displayName!, ct).ConfigureAwait(false);
                }

                if (emailChanges)
                {
                    await WriteColumnAsync(db, MemberSql.UpdateMemberEmail, organizationId, memberId, emailNormalized!, ct).ConfigureAwait(false);
                }
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return MemberMutationOutcome.Of(MemberMutationStatus.Conflict);
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditFor(nameChanges, emailChanges), ct).ConfigureAwait(false);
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

            using (NpgsqlCommand cmd = new(MemberSql.UpdateMemberPassword, db.Connection, db.Transaction))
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

    private static async Task WriteColumnAsync(
        OrganizationDbSession db,
        string sql,
        OrganizationId organizationId,
        MemberId memberId,
        string value,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);
        _ = cmd.Parameters.AddWithValue(value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<MemberStatus?> ReadLockedStatusAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(MemberSql.LockMemberStatus, db.Connection, db.Transaction);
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
        using NpgsqlCommand cmd = new(MemberSql.SetMemberStatus, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);
        _ = cmd.Parameters.AddWithValue((short)status);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
